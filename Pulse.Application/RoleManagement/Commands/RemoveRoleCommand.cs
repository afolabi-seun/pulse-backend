using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Users;
using Pulse.Domain.Engineers;
using MediatR;

namespace Pulse.Application.RoleManagement.Commands;

public record RemoveRoleCommand(
    Guid TargetEngineerId,
    string Role,
    Guid ActorId,
    string ActorRole,
    string? IpAddress) : IRequest<ServiceResult<UserDto>>;

/// <summary>
/// RBAC port (RB-04, Cadence's RemoveRoleCommand): takes one role away from a person, leaving any
/// other role they hold untouched — the mirror of GiveRoleCommand. Refused outright if it's their
/// only role (nobody can end up with none). Same department-scoping and RB-09 self-change block as
/// GiveRoleCommand. Deliberately does not port Cadence's RB-10 minimum-holders guard - see
/// GiveRoleCommand's own doc comment for why.
/// </summary>
public class RemoveRoleHandler : IRequestHandler<RemoveRoleCommand, ServiceResult<UserDto>>
{
    private readonly IEngineerRepository _engineers;
    private readonly ITeamRepository _teams;
    private readonly IAuditLogRepository _audit;
    private readonly IRealtimeNotifier _realtime;
    private readonly IRoleAssignmentSync _roleAssignments;
    private readonly IRoleAccessResolver _roleAccess;

    public RemoveRoleHandler(
        IEngineerRepository engineers, ITeamRepository teams, IAuditLogRepository audit,
        IRealtimeNotifier realtime, IRoleAssignmentSync roleAssignments, IRoleAccessResolver roleAccess)
    {
        _engineers = engineers;
        _teams = teams;
        _audit = audit;
        _realtime = realtime;
        _roleAssignments = roleAssignments;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<UserDto>> Handle(RemoveRoleCommand cmd, CancellationToken ct)
    {
        var engineer = await _engineers.GetByIdAsync(cmd.TargetEngineerId, ct);
        if (engineer is null)
            return ServiceResult<UserDto>.Fail("NOT_FOUND", $"User '{cmd.TargetEngineerId}' not found.");

        // RB-09: nobody can change a role they hold, even an unrestricted actor like Head of PMO.
        if (engineer.Id == cmd.ActorId)
            return ServiceResult<UserDto>.Fail("FORBIDDEN", "You cannot change your own role.");

        var (scope, scopeProblem) = await UserManagementScope.ResolveDepartmentAsync(
            cmd.ActorId, cmd.ActorRole, _engineers, _teams, _roleAccess, ct, "roles.assign");
        if (scopeProblem is not null)
            return ServiceResult<UserDto>.Fail(scopeProblem.Code, scopeProblem.Message);

        if (!scope!.IsUnrestricted)
        {
            if (await UserManagementScope.CheckTargetAsync(scope, engineer, _teams, ct) is { } targetProblem)
                return ServiceResult<UserDto>.Fail(targetProblem.Code, targetProblem.Message);

            var creatableRoles = Roles.CreatableByDeptHead(cmd.ActorRole);
            if (!creatableRoles.Contains(cmd.Role))
                return ServiceResult<UserDto>.Fail("FORBIDDEN", "You can only manage roles in your department.");
        }

        var activeRoles = await _roleAccess.GetActiveRoleNamesAsync(engineer.Id, ct);
        if (!activeRoles.Contains(cmd.Role))
            return ServiceResult<UserDto>.Ok(UserDto.From(engineer)); // not currently held — no-op

        if (activeRoles.Count == 1)
            return ServiceResult<UserDto>.Fail("BUSINESS_RULE_VIOLATION",
                "Cannot remove someone's only role — give them a replacement first.");

        await _roleAssignments.EndAssignmentAsync(engineer.Id, cmd.Role, ct);

        // If the removed role was the cached "primary" Engineer.Role, recompute it to the next-newest
        // still-active assignment.
        if (engineer.Role == cmd.Role)
        {
            var remaining = await _roleAssignments.ListActiveAsync(engineer.Id, ct);
            if (remaining.Count > 0)
                engineer.UpdateRole(remaining[0].RoleName); // ListActiveAsync orders newest-first
        }
        await _engineers.SaveChangesAsync(ct);

        await _audit.LogAsync("USER_ROLE_REMOVED", cmd.ActorId, cmd.IpAddress,
            $"User {cmd.TargetEngineerId} had role {cmd.Role} removed", ct);
        await _realtime.SendRoleChangedAsync(cmd.TargetEngineerId, ct);

        return ServiceResult<UserDto>.Ok(UserDto.From(engineer));
    }
}
