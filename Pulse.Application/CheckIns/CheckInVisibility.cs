using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;

namespace Pulse.Application.CheckIns;

/// <summary>
/// Who may view a given engineer's check-ins. Engineers see only their own; managers/heads see
/// per their scope (PMO/PM and Executive/HR/Accountant: all; department heads: their department; team leads: their team).
/// Used to close the get-by-id IDOR in <c>GetCheckInHandler</c> and to gate <c>ListCheckInsHandler</c>.
///
/// RBAC port (RB-20): driven by the already-resolved "checkins.view" Scope, not a role-name check —
/// mirrors <c>TimeEntryVisibility</c> exactly (same role shape, same reasoning for why actorRole
/// plays no further part once scope is known).
/// </summary>
public static class CheckInVisibility
{
    public static async Task<bool> CanViewAsync(
        Guid actorId, Guid targetEngineerId, Scope? scope,
        IEngineerRepository engineers, ITeamRepository teams, CancellationToken ct)
    {
        if (targetEngineerId == actorId) return true; // always your own
        if (scope == Scope.Organisation) return true;
        if (scope is not (Scope.Team or Scope.Department)) return false;

        var target = await engineers.GetByIdAsync(targetEngineerId, ct);
        if (target is null) return false;

        if (scope == Scope.Department)
        {
            // Department heads: target must be on a team in the same department.
            // A head with no team / no department is unscoped (matches ListCheckInsHandler).
            var caller = await engineers.GetByIdAsync(actorId, ct);
            if (caller?.TeamId is not Guid callerTeamId) return true;
            var callerTeam = await teams.GetByIdAsync(callerTeamId, ct);
            if (callerTeam?.Department is not string dept) return true;

            var deptTeamIds = (await teams.ListAllAsync(ct))
                .Where(t => t.Department == dept)
                .Select(t => t.Id)
                .ToHashSet();
            return target.TeamId.HasValue && deptTeamIds.Contains(target.TeamId.Value);
        }

        // Scope.Team: same team only (the caller's own team, not a led team).
        var teamCaller = await engineers.GetByIdAsync(actorId, ct);
        return teamCaller?.TeamId is not null && teamCaller.TeamId == target.TeamId;
    }
}
