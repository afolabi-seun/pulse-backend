using Pulse.Application.Auth;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;
using MediatR;

namespace Pulse.Application.RoleManagement.Commands;

/// <summary>The role editor's Save: stages several additions, removals and scope changes and submits them
/// at once. A null Scope removes the permission. Every change is checked up front, so a save either fully
/// succeeds or changes nothing: an unknown key, a scope the permission does not allow, a Locked-tier
/// attempt, or a roles.manage removal that would leave too few holders fails the whole batch. What is
/// then applied follows the per-permission tier: Standard at once, Protected raises a request.</summary>
public record RolePermissionChangeDto(string PermissionKey, string? Scope);
public record RolePermissionChangeOutcomeDto(string PermissionKey, string Outcome, string? Scope);
public record UpdateRolePermissionsResultDto(RoleDto Role, IReadOnlyList<RolePermissionChangeOutcomeDto> Outcomes);

public record UpdateRolePermissionsCommand(Guid RoleId, IReadOnlyList<RolePermissionChangeDto> Changes, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<UpdateRolePermissionsResultDto>>;

public class UpdateRolePermissionsHandler : IRequestHandler<UpdateRolePermissionsCommand, ServiceResult<UpdateRolePermissionsResultDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IPermissionGrantRequestRepository _requests;
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;
    private readonly PermissionGrantRequestNotifier _notifier;

    public UpdateRolePermissionsHandler(
        IRoleRepository roles, IPermissionGrantRequestRepository requests, IEngineerRepository engineers,
        IRoleAccessResolver roleAccess, IAuditLogRepository audit, PermissionGrantRequestNotifier notifier)
    {
        _roles = roles;
        _requests = requests;
        _engineers = engineers;
        _roleAccess = roleAccess;
        _audit = audit;
        _notifier = notifier;
    }

    private record ValidatedChange(string Key, Scope? NewScope, PermissionCatalog.Tier? Tier);

    public async Task<ServiceResult<UpdateRolePermissionsResultDto>> Handle(UpdateRolePermissionsCommand cmd, CancellationToken ct)
    {
        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
            return ServiceResult<UpdateRolePermissionsResultDto>.Fail("NOT_FOUND", $"Role '{cmd.RoleId}' not found.");
        if (!role.IsActive)
            return ServiceResult<UpdateRolePermissionsResultDto>.Fail("ROLE_INACTIVE", "A deactivated role's permissions cannot be edited.");

        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<UpdateRolePermissionsResultDto>.Fail(selfProblem.Code, selfProblem.Message);

        var validated = new List<ValidatedChange>();
        foreach (var change in cmd.Changes)
        {
            if (change.Scope is null)
            {
                validated.Add(new ValidatedChange(change.PermissionKey, null, null));
                continue;
            }

            if (!PermissionCatalog.All.TryGetValue(change.PermissionKey, out var permission))
                return ServiceResult<UpdateRolePermissionsResultDto>.Fail("NOT_FOUND", $"Unknown permission '{change.PermissionKey}'.");
            if (!Enum.TryParse<Scope>(change.Scope, out var scope) || !permission.TierByScope.TryGetValue(scope, out var tier))
                return ServiceResult<UpdateRolePermissionsResultDto>.Fail("INVALID_SCOPE", $"'{change.PermissionKey}' does not allow {change.Scope} scope.");
            if (tier == PermissionCatalog.Tier.Locked)
                return ServiceResult<UpdateRolePermissionsResultDto>.Fail("LOCKED_PERMISSION", $"'{change.PermissionKey}' is Locked and cannot be granted in the app.");

            validated.Add(new ValidatedChange(change.PermissionKey, scope, tier));
        }

        // Removing roles.manage, or narrowing it below Organisation, takes it from every holder of this role at once.
        foreach (var change in validated.Where(v => v.Key == "roles.manage"))
        {
            var current = role.Permissions.FirstOrDefault(p => p.PermissionKey == "roles.manage");
            if (current is null) continue;
            if (change.NewScope is { } s && s >= Scope.Organisation) continue;

            if (await RolesManageMinimumHoldersGuard.CheckForGrantRevocationAsync(_roles, _engineers, role, "roles.manage", current.Scope, ct) is { } holdersProblem)
                return ServiceResult<UpdateRolePermissionsResultDto>.Fail(holdersProblem.Code, holdersProblem.Message);
        }

        var outcomes = new List<RolePermissionChangeOutcomeDto>();
        var raised = new List<PermissionGrantRequest>();
        foreach (var change in validated)
        {
            if (change.NewScope is null)
            {
                if (!role.Permissions.Any(p => p.PermissionKey == change.Key))
                    continue; // nothing to remove is not an error
                role.Revoke(change.Key);
                outcomes.Add(new(change.Key, "Revoked", null));
                await _audit.LogAsync("ROLE_PERMISSION_REVOKED", cmd.ActorId, cmd.IpAddress,
                    $"Revoked '{change.Key}' from role '{role.Id}' ({role.Name})", ct);
                continue;
            }

            var scope = change.NewScope.Value;
            if (role.Permissions.FirstOrDefault(p => p.PermissionKey == change.Key)?.Scope == scope)
                continue; // already exactly this

            if (change.Tier == PermissionCatalog.Tier.Standard)
            {
                role.Grant(change.Key, scope);
                outcomes.Add(new(change.Key, "Applied", scope.ToString()));
                await _audit.LogAsync("ROLE_PERMISSION_GRANTED", cmd.ActorId, cmd.IpAddress,
                    $"Granted '{change.Key}' at {scope} to role '{role.Id}' ({role.Name})", ct);
                continue;
            }

            if (await _requests.GetPendingAsync(role.Id, change.Key, ct) is not null)
            {
                outcomes.Add(new(change.Key, "AlreadyPending", scope.ToString()));
                continue;
            }

            var request = PermissionGrantRequest.Create(role.Id, change.Key, scope, cmd.ActorId);
            await _requests.AddAsync(request, ct);
            raised.Add(request);
            outcomes.Add(new(change.Key, "PendingApproval", scope.ToString()));
            await _audit.LogAsync("ROLE_PERMISSION_GRANT_REQUESTED", cmd.ActorId, cmd.IpAddress,
                $"Requested '{change.Key}' at {scope} for role '{role.Id}' ({role.Name}) (request '{request.Id}')", ct);
        }

        // Grants, revocations and requests are all staged on the same context: one save commits the batch.
        await _roles.SaveChangesAsync(ct);
        foreach (var request in raised)
            await _notifier.RequestedAsync(request, role.Name, ct);

        return ServiceResult<UpdateRolePermissionsResultDto>.Ok(
            new(await RoleDto.ForAsync(role, _engineers, ct), outcomes));
    }
}

/// <summary>Puts a starter role back to its original definition: every current grant is replaced by the
/// starter set. Taking away, narrowing and keeping permissions applies at once; a sensitive permission the
/// reset would add or widen is raised as a request instead, since the starter set is not proof it was ever approved.</summary>
public record ResetRoleCommand(Guid RoleId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<RoleDto>>;

public class ResetRoleHandler : IRequestHandler<ResetRoleCommand, ServiceResult<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IPermissionGrantRequestRepository _requests;
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;
    private readonly PermissionGrantRequestNotifier _notifier;

    public ResetRoleHandler(
        IRoleRepository roles, IPermissionGrantRequestRepository requests, IEngineerRepository engineers,
        IRoleAccessResolver roleAccess, IAuditLogRepository audit, PermissionGrantRequestNotifier notifier)
    {
        _roles = roles;
        _requests = requests;
        _engineers = engineers;
        _roleAccess = roleAccess;
        _audit = audit;
        _notifier = notifier;
    }

    public async Task<ServiceResult<RoleDto>> Handle(ResetRoleCommand cmd, CancellationToken ct)
    {
        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
            return ServiceResult<RoleDto>.Fail("NOT_FOUND", $"Role '{cmd.RoleId}' not found.");
        if (!role.IsStarterRole)
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", "Only starter roles can be reset.");

        var seed = RoleCatalogSeed.Roles.FirstOrDefault(r => r.IsStarterRole && r.Name == role.Name);
        if (seed is null)
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", $"No starter definition exists for '{role.Name}'.");
        var defaults = seed.Grants.Select(g => (g.PermissionKey, g.Scope)).ToList();

        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<RoleDto>.Fail(selfProblem.Code, selfProblem.Message);

        var current = role.Permissions.FirstOrDefault(p => p.PermissionKey == "roles.manage");
        if (current is not null && defaults.All(d => d.PermissionKey != "roles.manage")
            && await RolesManageMinimumHoldersGuard.CheckForGrantRevocationAsync(_roles, _engineers, role, "roles.manage", current.Scope, ct) is { } holdersProblem)
            return ServiceResult<RoleDto>.Fail(holdersProblem.Code, holdersProblem.Message);

        foreach (var existingKey in role.Permissions.Select(p => p.PermissionKey).ToList())
            if (defaults.All(d => d.PermissionKey != existingKey))
                role.Revoke(existingKey);

        var awaiting = new List<string>();
        var raised = new List<PermissionGrantRequest>();
        foreach (var (key, scope) in defaults)
        {
            var held = role.Permissions.FirstOrDefault(p => p.PermissionKey == key);
            if (held?.Scope == scope)
                continue;

            var adds = held is null || scope > held.Scope;
            if (!adds || !IsProtected(key, scope))
            {
                role.Grant(key, scope);
                continue;
            }

            awaiting.Add(key);
            if (await _requests.GetPendingAsync(role.Id, key, ct) is not null)
                continue;

            var request = PermissionGrantRequest.Create(role.Id, key, scope, cmd.ActorId);
            await _requests.AddAsync(request, ct);
            raised.Add(request);
            await _audit.LogAsync("ROLE_PERMISSION_GRANT_REQUESTED", cmd.ActorId, cmd.IpAddress,
                $"Reset: requested '{key}' at {scope} for role '{role.Id}' ({role.Name}) (request '{request.Id}')", ct);
        }

        await _roles.SaveChangesAsync(ct);
        foreach (var request in raised)
            await _notifier.RequestedAsync(request, role.Name, ct);

        await _audit.LogAsync("ROLE_RESET", cmd.ActorId, cmd.IpAddress,
            $"Reset role '{role.Id}' ({role.Name}) to its original definition", ct);

        return ServiceResult<RoleDto>.Ok(await RoleDto.ForAsync(role, _engineers, ct) with
        {
            PermissionsAwaitingApproval = awaiting.Count > 0 ? awaiting : null,
        });
    }

    private static bool IsProtected(string key, Scope scope) =>
        PermissionCatalog.All.TryGetValue(key, out var permission)
        && permission.TierByScope.TryGetValue(scope, out var tier)
        && tier == PermissionCatalog.Tier.Protected;
}
