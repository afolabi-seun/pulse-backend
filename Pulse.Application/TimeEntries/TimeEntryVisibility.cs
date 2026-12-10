using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;

namespace Pulse.Application.TimeEntries;

/// <summary>
/// Who may view a given engineer's time entries. Mirrors <c>CheckInVisibility</c>: engineers see
/// only their own; managers/heads see per their scope (PMO/PM/HeadOfProduct: all; department
/// heads: their department; team leads: their team; Executive/HR/Accountant: all, read-only).
///
/// RBAC port (RB-20): driven by the already-resolved "time.view" Scope, not a role-name check.
/// Unlike ProjectAccessPolicy, there is no role-dependent choice of mechanic once scope is known —
/// every Team-scope holder (TeamLead and ProductManager alike) is scoped to their OWN
/// Engineer.TeamId, never a led team — so the caller's role plays no further part here.
/// </summary>
public static class TimeEntryVisibility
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
            // A head with no team / no department is unscoped (matches GetTimeEntrySummaryQuery).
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
