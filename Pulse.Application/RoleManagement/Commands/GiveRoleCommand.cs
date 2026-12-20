using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Users;
using Pulse.Domain.Engineers;
using Pulse.Domain.RoleManagement;
using MediatR;

namespace Pulse.Application.RoleManagement.Commands;

public record GiveRoleCommand(
    Guid TargetEngineerId,
    string Role,
    DateOnly? EndDate,
    Guid ActorId,
    string ActorRole,
    string? IpAddress) : IRequest<ServiceResult<UserDto>>;

/// <summary>
/// RBAC port (RB-04/RB-05, Cadence's GiveRoleCommand): gives a person an additional role, alongside
/// any they already hold — the union of every active role's grants is their access
/// (IRoleAccessResolver), so giving never takes anything away. A sensitive role (see SensitiveRoles) raises a request instead. Optionally end-dated (RB-05); access
/// ends automatically on that date (every resolver query already filters on it), and
/// RoleAssignmentExpiryReminderJob warns both the holder and the assigner 3 days before.
///
/// Replaces the old "set the one role via UpdateUserCommand" path entirely - reuses the same
/// department-scoping (UserManagementScope) and RB-09 self-change block that path used.
///
/// Deliberately does NOT port Cadence's richer CallerActiveRoles/CheckTargetAsync/RB-10
/// minimum-holders machinery: Pulse's UserManagementScope is role-eligibility only (no target
/// team/department membership check - see its own doc comment), and nobody in Pulse holds
/// roles.manage through a dedicated admin screen yet (that's Phase 5), so there is no
/// "accidentally lock everyone out of Roles" risk this guards against today. Revisit if/when
/// Phase 5 ships.
/// </summary>
public class GiveRoleHandler : IRequestHandler<GiveRoleCommand, ServiceResult<UserDto>>
{
    private readonly IEngineerRepository _engineers;
    private readonly IAuditLogRepository _audit;
    private readonly IRealtimeNotifier _realtime;
    private readonly IRoleAssignmentSync _roleAssignments;
    private readonly IRoleAccessResolver _roleAccess;

    private readonly IRoleRepository _roles;
    private readonly IRoleAssignmentRequestRepository _requests;
    private readonly RoleAssignmentRequestNotifier _notifier;

    public GiveRoleHandler(
        IEngineerRepository engineers, IAuditLogRepository audit,
        IRealtimeNotifier realtime, IRoleAssignmentSync roleAssignments, IRoleAccessResolver roleAccess,
        IRoleRepository roles, IRoleAssignmentRequestRepository requests, RoleAssignmentRequestNotifier notifier)
    {
        _roles = roles;
        _requests = requests;
        _notifier = notifier;
        _engineers = engineers;
        _audit = audit;
        _realtime = realtime;
        _roleAssignments = roleAssignments;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<UserDto>> Handle(GiveRoleCommand cmd, CancellationToken ct)
    {
        var engineer = await _engineers.GetByIdAsync(cmd.TargetEngineerId, ct);
        if (engineer is null)
            return ServiceResult<UserDto>.Fail("NOT_FOUND", $"User '{cmd.TargetEngineerId}' not found.");

        // RB-09: nobody can change a role they hold, even an unrestricted actor like Head of PMO.
        if (engineer.Id == cmd.ActorId)
            return ServiceResult<UserDto>.Fail("FORBIDDEN", "You cannot change your own role.");

        if (!Roles.All.Contains(cmd.Role))
            return ServiceResult<UserDto>.Fail("VALIDATION_ERROR", $"'{cmd.Role}' is not a valid role.");

        if (cmd.EndDate is DateOnly end && end < DateOnly.FromDateTime(DateTime.UtcNow))
            return ServiceResult<UserDto>.Fail("VALIDATION_ERROR", "End date cannot be in the past.");

        var (isOrgWide, scopeProblem) = await UserManagementScope.ResolveAsync(cmd.ActorId, _roleAccess, ct, "roles.assign");
        if (scopeProblem is not null)
            return ServiceResult<UserDto>.Fail(scopeProblem.Code, scopeProblem.Message);

        if (isOrgWide != true)
        {
            var creatableRoles = Roles.CreatableByDeptHead(cmd.ActorRole);
            if (!creatableRoles.Contains(cmd.Role))
                return ServiceResult<UserDto>.Fail("FORBIDDEN", "You can only assign roles in your department.");
        }

        var activeRoles = await _roleAccess.GetActiveRoleNamesAsync(engineer.Id, ct);
        if (activeRoles.Contains(cmd.Role))
            return ServiceResult<UserDto>.Ok(UserDto.From(engineer)); // already holds it — no-op

        // A sensitive role waits for a second person. Removing a role never does.
        if (await SensitiveRoles.IsSensitiveAsync(cmd.Role, _roles, ct))
        {
            var pending = await _requests.GetPendingAsync(engineer.Id, cmd.Role, ct);
            if (pending is not null && pending.ExpiresAt <= DateTime.UtcNow)
            {
                // Lapsed but not yet swept by the daily job: close it so it can be asked again.
                pending.Expire(DateTime.UtcNow);
                await _requests.SaveChangesAsync(ct);
                pending = null;
            }

            if (pending is not null && pending.EndDate != cmd.EndDate)
            {
                // Asked again with a different end date: the newest ask is the one to be approved.
                pending.Supersede();
                await _requests.SaveChangesAsync(ct);
                await _audit.LogAsync("USER_ROLE_REQUEST_REPLACED", cmd.ActorId, cmd.IpAddress,
                    $"Replaced the pending request for role {cmd.Role} for user {engineer.Id} with a new end date (request '{pending.Id}')", ct);
                pending = null;
            }

            if (pending is null)
            {
                var request = RoleAssignmentRequest.Create(engineer.Id, cmd.Role, cmd.EndDate, cmd.ActorId);
                await _requests.AddAsync(request, ct);
                await _requests.SaveChangesAsync(ct);
                await _audit.LogAsync("USER_ROLE_REQUESTED", cmd.ActorId, cmd.IpAddress,
                    $"Requested role {cmd.Role} for user {engineer.Id} (request '{request.Id}')", ct);
                await _notifier.RequestedAsync(request, ct);
            }

            return ServiceResult<UserDto>.Ok(UserDto.From(engineer) with { RoleAwaitingApproval = cmd.Role });
        }

        await _roleAssignments.EnsureAssignedAsync(engineer.Id, engineer.OrganizationId, cmd.Role, cmd.ActorId, cmd.EndDate, ct);

        // The newest active assignment is the "primary" role Engineer.Role caches for display and
        // the JWT claim — the role just given, since it's the newest.
        engineer.UpdateRole(cmd.Role);
        await _engineers.SaveChangesAsync(ct);

        await _audit.LogAsync("USER_ROLE_GIVEN", cmd.ActorId, cmd.IpAddress,
            $"User {cmd.TargetEngineerId} given role {cmd.Role}" + (cmd.EndDate is DateOnly d ? $" until {d:yyyy-MM-dd}" : ""), ct);
        await _realtime.SendRoleChangedAsync(cmd.TargetEngineerId, ct);

        return ServiceResult<UserDto>.Ok(UserDto.From(engineer));
    }
}
