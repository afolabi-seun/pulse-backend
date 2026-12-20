using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.RoleManagement;
using Pulse.Domain.Common;
using Pulse.Domain.RoleManagement;
using Pulse.Domain.Tasks;
using MediatR;

namespace Pulse.Application.Users.Commands;

public record UpdateUserCommand(
    Guid UserId,
    bool? IsActive,
    bool? UnlockAccount,
    Guid? TeamId,
    bool? IsQa,
    Discipline? Discipline,
    Guid ActorId,
    string ActorRole,
    string? IpAddress) : IRequest<ServiceResult<UserDto>>;

/// <summary>
/// Partial update of a user account: activate/deactivate, or manual account unlock. Each field is
/// optional — only supplied fields are applied. Audit entries are written for activation state
/// changes. Reactivating does not hand back a sensitive role on one person's say: each is taken off and
/// raised as a new request for a second person. RB-04: role changes live in their own commands - see GiveRoleCommand/RemoveRoleCommand -
/// since a person can hold several roles at once, "update the role" no longer means anything here.
/// </summary>
public class UpdateUserHandler : IRequestHandler<UpdateUserCommand, ServiceResult<UserDto>>
{
    private readonly IEngineerRepository _engineers;
    private readonly ITeamRepository _teams;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;

    private readonly IRoleRepository _roles;
    private readonly IRoleAssignmentSync _roleAssignments;
    private readonly IRoleAssignmentRequestRepository _requests;
    private readonly RoleAssignmentRequestNotifier _notifier;

    public UpdateUserHandler(
        IEngineerRepository engineers, ITeamRepository teams, IAuditLogRepository audit,
        IRoleRepository roles, IRoleAssignmentSync roleAssignments, IRoleAssignmentRequestRepository requests,
        RoleAssignmentRequestNotifier notifier, IRoleAccessResolver roleAccess)
    {
        _roleAccess = roleAccess;
        _roles = roles;
        _roleAssignments = roleAssignments;
        _requests = requests;
        _notifier = notifier;
        _engineers = engineers;
        _teams = teams;
        _audit = audit;
    }

    public async Task<ServiceResult<UserDto>> Handle(UpdateUserCommand cmd, CancellationToken ct)
    {
        var engineer = await _engineers.GetByIdAsync(cmd.UserId, ct);
        if (engineer is null)
            return ServiceResult<UserDto>.Fail("NOT_FOUND", $"User '{cmd.UserId}' not found.");

        var (scope, scopeProblem) = await UserManagementScope.ResolveDepartmentAsync(
            cmd.ActorId, cmd.ActorRole, _engineers, _teams, _roleAccess, ct);
        if (scopeProblem is not null)
            return ServiceResult<UserDto>.Fail(scopeProblem.Code, scopeProblem.Message);

        // RB-09: nobody can change their own active status or lock, even an unrestricted actor.
        if (engineer.Id == cmd.ActorId && (cmd.IsActive is not null || cmd.UnlockAccount is not null))
            return ServiceResult<UserDto>.Fail("FORBIDDEN", "You cannot change your own active status or lock.");

        if (!scope!.IsUnrestricted)
        {
            if (engineer.Id != cmd.ActorId && await UserManagementScope.CheckTargetAsync(scope, engineer, _teams, ct) is { } targetProblem)
                return ServiceResult<UserDto>.Fail(targetProblem.Code, targetProblem.Message);

            if (cmd.TeamId is Guid newTeamId
                && await UserManagementScope.CheckTeamAsync(scope, newTeamId, _teams, ct) is { } teamProblem)
                return ServiceResult<UserDto>.Fail(teamProblem.Code, teamProblem.Message);
        }

        // A QA engineer with no discipline is invisible to discipline-based QA routing (both the
        // auto-assign-on-send-to-QA match and the assignee picker's discipline filter) — fail
        // fast rather than silently produce a QA flag nobody's routing logic can ever act on.
        // Discipline can only ever be set here, never cleared, so the only way this combination
        // can arise is IsQa turning true while the engineer's existing discipline is still unset.
        var resultingIsQa = cmd.IsQa ?? engineer.IsQa;
        var resultingDiscipline = cmd.Discipline ?? engineer.Discipline;
        if (resultingIsQa && resultingDiscipline is null)
            return ServiceResult<UserDto>.Fail("BUSINESS_RULE_VIOLATION",
                "A discipline is required for a QA engineer — set one along with this change.");

        // Worked out before anything changes, so a refusal leaves the account exactly as it was.
        var toReapprove = new List<RoleAssignmentDetail>();
        var keptRoles = new List<RoleAssignmentDetail>();
        if (cmd.IsActive == true && !engineer.IsActive)
        {
            foreach (var held in await _roleAssignments.ListActiveAsync(engineer.Id, ct))
                (await SensitiveRoles.IsSensitiveAsync(held.RoleName, _roles, ct) ? toReapprove : keptRoles).Add(held);

            if (toReapprove.Count > 0 && keptRoles.Count == 0)
                return ServiceResult<UserDto>.Fail("BUSINESS_RULE_VIOLATION",
                    "Every role this person holds needs a second person's approval. Give them a role that does not, then reactivate.");
        }

        try
        {
            if (cmd.IsActive.HasValue)
            {
                if (cmd.IsActive.Value && !engineer.IsActive)
                {
                    engineer.Reactivate();
                    await _audit.LogAsync("USER_REACTIVATED", cmd.ActorId, cmd.IpAddress,
                        $"User {cmd.UserId} reactivated", ct);
                }
                else if (!cmd.IsActive.Value && engineer.IsActive)
                {
                    engineer.Deactivate();
                    await _audit.LogAsync("USER_DEACTIVATED", cmd.ActorId, cmd.IpAddress,
                        $"User {cmd.UserId} deactivated", ct);
                }
            }

            if (cmd.UnlockAccount is true && engineer.IsLockedOut())
            {
                engineer.UnlockAccount();
                await _audit.LogAsync("USER_UNLOCKED", cmd.ActorId, cmd.IpAddress,
                    $"User {cmd.UserId} manually unlocked", ct);
            }

            if (cmd.TeamId is Guid teamId)
            {
                var team = await _teams.GetByIdAsync(teamId, ct);
                if (team is not null)
                {
                    engineer.SetTeam(team.Name);
                    engineer.AssignToTeam(team.Id);
                }
            }

            if (cmd.IsQa.HasValue)
                engineer.SetIsQa(cmd.IsQa.Value);

            if (cmd.Discipline.HasValue)
                engineer.SetDiscipline(cmd.Discipline.Value);
        }
        catch (DomainException ex)
        {
            return ServiceResult<UserDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        // Take the sensitive roles off before the reactivation is saved, so a failure part-way leaves
        // the account inactive rather than active with them.
        foreach (var held in toReapprove)
            await _roleAssignments.EndAssignmentAsync(engineer.Id, held.RoleName, ct);
        if (toReapprove.Any(r => r.RoleName == engineer.Role))
            engineer.UpdateRole(keptRoles[0].RoleName); // ListActiveAsync orders newest-first

        await _engineers.SaveChangesAsync(ct);

        foreach (var held in toReapprove)
            await RequestAgainAsync(engineer.Id, held, cmd, ct);

        return ServiceResult<UserDto>.Ok(UserDto.From(engineer) with
        {
            RolesSentForApproval = toReapprove.Count > 0 ? toReapprove.Select(r => r.RoleName).ToList() : null,
        });
    }

    private async Task RequestAgainAsync(Guid engineerId, RoleAssignmentDetail held, UpdateUserCommand cmd, CancellationToken ct)
    {
        // A request still waiting from before is replaced, so this one carries the end date they held.
        var pending = await _requests.GetPendingAsync(engineerId, held.RoleName, ct);
        if (pending is not null)
        {
            pending.Supersede();
            await _requests.SaveChangesAsync(ct);
        }

        var request = RoleAssignmentRequest.Create(engineerId, held.RoleName, held.EndDate, cmd.ActorId);
        await _requests.AddAsync(request, ct);
        await _requests.SaveChangesAsync(ct);
        await _audit.LogAsync("USER_ROLE_REQUESTED", cmd.ActorId, cmd.IpAddress,
            $"Reactivation: role {held.RoleName} for user {engineerId} needs approval again (request '{request.Id}')", ct);
        await _notifier.RequestedAsync(request, ct);
    }
}
