using Pulse.Application.Auth;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Common;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;
using MediatR;

namespace Pulse.Application.RoleManagement.Commands;

/// <summary>Asks to give a role one permission. Standard tier applies at once; Protected tier raises a
/// request a second person must approve; Locked tier is refused outright.</summary>
public record RequestPermissionGrantCommand(Guid RoleId, string PermissionKey, Scope Scope, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<PermissionGrantOutcomeDto>>;

public class RequestPermissionGrantHandler : IRequestHandler<RequestPermissionGrantCommand, ServiceResult<PermissionGrantOutcomeDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IPermissionGrantRequestRepository _requests;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;
    private readonly PermissionGrantRequestNotifier _notifier;

    public RequestPermissionGrantHandler(
        IRoleRepository roles, IPermissionGrantRequestRepository requests, IRoleAccessResolver roleAccess,
        IAuditLogRepository audit, PermissionGrantRequestNotifier notifier)
    {
        _roles = roles;
        _requests = requests;
        _roleAccess = roleAccess;
        _audit = audit;
        _notifier = notifier;
    }

    public async Task<ServiceResult<PermissionGrantOutcomeDto>> Handle(RequestPermissionGrantCommand cmd, CancellationToken ct)
    {
        if (!PermissionCatalog.All.TryGetValue(cmd.PermissionKey, out var permission))
            return ServiceResult<PermissionGrantOutcomeDto>.Fail("NOT_FOUND", $"Unknown permission '{cmd.PermissionKey}'.");
        if (!permission.TierByScope.TryGetValue(cmd.Scope, out var tier))
            return ServiceResult<PermissionGrantOutcomeDto>.Fail("INVALID_SCOPE", $"'{cmd.PermissionKey}' does not allow {cmd.Scope} scope.");

        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
            return ServiceResult<PermissionGrantOutcomeDto>.Fail("NOT_FOUND", $"Role '{cmd.RoleId}' not found.");
        if (!role.IsActive)
            return ServiceResult<PermissionGrantOutcomeDto>.Fail("ROLE_INACTIVE", "A deactivated role cannot be given new permissions.");

        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<PermissionGrantOutcomeDto>.Fail(selfProblem.Code, selfProblem.Message);

        switch (tier)
        {
            case PermissionCatalog.Tier.Locked:
                await _audit.LogAsync("ROLE_PERMISSION_GRANT_REFUSED_LOCKED", cmd.ActorId, cmd.IpAddress,
                    $"Refused: '{cmd.PermissionKey}' at {cmd.Scope} is Locked and cannot be granted in the app (role '{role.Id}').", ct);
                return ServiceResult<PermissionGrantOutcomeDto>.Fail("LOCKED_PERMISSION", $"'{cmd.PermissionKey}' is Locked and cannot be granted in the app.");

            case PermissionCatalog.Tier.Standard:
                role.Grant(cmd.PermissionKey, cmd.Scope);
                await _roles.SaveChangesAsync(ct);
                await _audit.LogAsync("ROLE_PERMISSION_GRANTED", cmd.ActorId, cmd.IpAddress,
                    $"Granted '{cmd.PermissionKey}' at {cmd.Scope} to role '{role.Id}'.", ct);
                return ServiceResult<PermissionGrantOutcomeDto>.Ok(new("Applied", role.Id, cmd.PermissionKey, cmd.Scope.ToString(), null));

            case PermissionCatalog.Tier.Protected:
            {
                if (await _requests.GetPendingAsync(cmd.RoleId, cmd.PermissionKey, ct) is not null)
                    return ServiceResult<PermissionGrantOutcomeDto>.Fail("DUPLICATE_PENDING", "A request for this permission is already pending for this role.");

                var request = PermissionGrantRequest.Create(cmd.RoleId, cmd.PermissionKey, cmd.Scope, cmd.ActorId);
                await _requests.AddAsync(request, ct);
                await _requests.SaveChangesAsync(ct);

                await _audit.LogAsync("ROLE_PERMISSION_GRANT_REQUESTED", cmd.ActorId, cmd.IpAddress,
                    $"Requested '{cmd.PermissionKey}' at {cmd.Scope} for role '{role.Id}' (request '{request.Id}').", ct);
                await _notifier.RequestedAsync(request, role.Name, ct);

                return ServiceResult<PermissionGrantOutcomeDto>.Ok(
                    new("PendingApproval", role.Id, cmd.PermissionKey, cmd.Scope.ToString(), PermissionGrantRequestDto.From(request)));
            }

            default:
                return ServiceResult<PermissionGrantOutcomeDto>.Fail("VALIDATION_ERROR", $"Unknown tier '{tier}'.");
        }
    }
}

/// <summary>Takes a permission away from a role. Immediate at every tier: a second approver gates giving
/// access, never removing it.</summary>
public record RevokePermissionGrantCommand(Guid RoleId, string PermissionKey, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<RoleDto>>;

public class RevokePermissionGrantHandler : IRequestHandler<RevokePermissionGrantCommand, ServiceResult<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;

    public RevokePermissionGrantHandler(
        IRoleRepository roles, IEngineerRepository engineers, IRoleAccessResolver roleAccess, IAuditLogRepository audit)
    {
        _roles = roles;
        _engineers = engineers;
        _roleAccess = roleAccess;
        _audit = audit;
    }

    public async Task<ServiceResult<RoleDto>> Handle(RevokePermissionGrantCommand cmd, CancellationToken ct)
    {
        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
            return ServiceResult<RoleDto>.Fail("NOT_FOUND", $"Role '{cmd.RoleId}' not found.");
        if (!role.IsActive)
            return ServiceResult<RoleDto>.Fail("ROLE_INACTIVE", "A deactivated role's permissions cannot be edited.");

        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<RoleDto>.Fail(selfProblem.Code, selfProblem.Message);

        var grant = role.Permissions.FirstOrDefault(p => p.PermissionKey == cmd.PermissionKey);
        if (grant is null)
            return ServiceResult<RoleDto>.Fail("NOT_FOUND", $"Role '{role.Name}' does not currently hold '{cmd.PermissionKey}'.");

        if (await RolesManageMinimumHoldersGuard.CheckForGrantRevocationAsync(_roles, _engineers, role, cmd.PermissionKey, grant.Scope, ct) is { } holdersProblem)
            return ServiceResult<RoleDto>.Fail(holdersProblem.Code, holdersProblem.Message);

        role.Revoke(cmd.PermissionKey);
        await _roles.SaveChangesAsync(ct);

        await _audit.LogAsync("ROLE_PERMISSION_REVOKED", cmd.ActorId, cmd.IpAddress,
            $"Revoked '{cmd.PermissionKey}' ({grant.Scope}) from role '{role.Id}' ({role.Name})", ct);

        return ServiceResult<RoleDto>.Ok(await RoleDto.ForAsync(role, _engineers, ct));
    }
}

public record ApprovePermissionGrantCommand(Guid RequestId, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<PermissionGrantRequestDto>>;

public record RejectPermissionGrantCommand(Guid RequestId, string? Reason, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<PermissionGrantRequestDto>>;

public class ApprovePermissionGrantHandler : IRequestHandler<ApprovePermissionGrantCommand, ServiceResult<PermissionGrantRequestDto>>
{
    private readonly IPermissionGrantRequestRepository _requests;
    private readonly IRoleRepository _roles;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;
    private readonly PermissionGrantRequestNotifier _notifier;

    public ApprovePermissionGrantHandler(
        IPermissionGrantRequestRepository requests, IRoleRepository roles, IRoleAccessResolver roleAccess,
        IAuditLogRepository audit, PermissionGrantRequestNotifier notifier)
    {
        _requests = requests;
        _roles = roles;
        _roleAccess = roleAccess;
        _audit = audit;
        _notifier = notifier;
    }

    public async Task<ServiceResult<PermissionGrantRequestDto>> Handle(ApprovePermissionGrantCommand cmd, CancellationToken ct)
    {
        var request = await _requests.GetByIdAsync(cmd.RequestId, ct);
        if (request is null)
            return ServiceResult<PermissionGrantRequestDto>.Fail("NOT_FOUND", $"Grant request '{cmd.RequestId}' not found.");
        if (request.ExpiresAt <= DateTime.UtcNow)
            return ServiceResult<PermissionGrantRequestDto>.Fail("BUSINESS_RULE_VIOLATION", "This request has expired. Ask again.");

        var role = await _roles.GetByIdAsync(request.RoleId, ct);
        if (role is null)
            return ServiceResult<PermissionGrantRequestDto>.Fail("NOT_FOUND", $"Role '{request.RoleId}' not found.");
        // A role deactivated while the request waited must not quietly absorb the decision.
        if (!role.IsActive)
            return ServiceResult<PermissionGrantRequestDto>.Fail("ROLE_INACTIVE", "This role has been deactivated; the request cannot be approved.");

        // The requester cannot approve their own request (the entity enforces that); this also stops a
        // different holder of the same role from approving a change to the role they hold.
        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<PermissionGrantRequestDto>.Fail(selfProblem.Code, selfProblem.Message);

        try
        {
            request.Approve(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<PermissionGrantRequestDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        role.Grant(request.PermissionKey, request.Scope);
        await _requests.SaveChangesAsync(ct);

        await _audit.LogAsync("ROLE_PERMISSION_GRANT_APPROVED", cmd.ActorId, cmd.IpAddress,
            $"Approved '{request.PermissionKey}' at {request.Scope} for role '{role.Id}' (request '{request.Id}').", ct);
        await _notifier.ApprovedAsync(request, role.Name, ct);

        return ServiceResult<PermissionGrantRequestDto>.Ok(PermissionGrantRequestDto.From(request));
    }
}

public class RejectPermissionGrantHandler : IRequestHandler<RejectPermissionGrantCommand, ServiceResult<PermissionGrantRequestDto>>
{
    private readonly IPermissionGrantRequestRepository _requests;
    private readonly IRoleRepository _roles;
    private readonly IAuditLogRepository _audit;
    private readonly PermissionGrantRequestNotifier _notifier;

    public RejectPermissionGrantHandler(
        IPermissionGrantRequestRepository requests, IRoleRepository roles, IAuditLogRepository audit, PermissionGrantRequestNotifier notifier)
    {
        _requests = requests;
        _roles = roles;
        _audit = audit;
        _notifier = notifier;
    }

    public async Task<ServiceResult<PermissionGrantRequestDto>> Handle(RejectPermissionGrantCommand cmd, CancellationToken ct)
    {
        var request = await _requests.GetByIdAsync(cmd.RequestId, ct);
        if (request is null)
            return ServiceResult<PermissionGrantRequestDto>.Fail("NOT_FOUND", $"Grant request '{cmd.RequestId}' not found.");

        try
        {
            request.Reject(cmd.ActorId, cmd.Reason);
        }
        catch (DomainException ex)
        {
            return ServiceResult<PermissionGrantRequestDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _requests.SaveChangesAsync(ct);
        await _audit.LogAsync("ROLE_PERMISSION_GRANT_REJECTED", cmd.ActorId, cmd.IpAddress,
            $"Rejected '{request.PermissionKey}' at {request.Scope} for role '{request.RoleId}' (request '{request.Id}')."
            + (cmd.Reason is not null ? $" Reason: {cmd.Reason}" : ""), ct);

        var role = await _roles.GetByIdAsync(request.RoleId, ct);
        await _notifier.RejectedAsync(request, role?.Name ?? "role", ct);

        return ServiceResult<PermissionGrantRequestDto>.Ok(PermissionGrantRequestDto.From(request));
    }
}
