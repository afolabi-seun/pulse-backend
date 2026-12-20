using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;

namespace Pulse.Application.Users;

/// <summary>
/// RBAC port (RB-20) of Cadence's UserManagementScope. Organisation scope is unrestricted; Department scope
/// confines the caller to their own department:
///   - the person they act on must hold a role they may manage (<see cref="Roles.CreatableByDeptHead"/>:
///     never a head, executive, HR or accountant) and be in a team of their department, or in no team yet;
///   - any team they place someone in must be a team of their department.
/// A caller with no team, or whose team has no department, may manage nobody.
/// </summary>
public static class UserManagementScope
{
    public record Problem(string Code, string Message);

    /// <param name="permissionKey">Defaults to "users.manage"; ImportUsersCommand passes
    /// "import.users" instead — a genuinely different permission (AnyHead-gated, excludes
    /// project_manager/product_manager, unlike users.manage's PmOrAbove), but the exact same
    /// Organisation-vs-Department-vs-nothing shape once resolved.</param>
    public static async Task<(bool? IsOrgWide, Problem? Problem)> ResolveAsync(
        Guid actorId, IRoleAccessResolver resolver, CancellationToken ct, string permissionKey = "users.manage")
    {
        var resolved = await resolver.ResolveAsync(actorId, ct);
        var scope = resolved.TryGetValue(permissionKey, out var granted) ? granted : (Scope?)null;

        return scope switch
        {
            Scope.Organisation => (true, null),
            Scope.Department => (false, null),
            _ => (null, new Problem("FORBIDDEN", "You do not have access to manage users.")),
        };
    }

    /// <param name="Department">The caller's department; <c>null</c> means unrestricted.</param>
    public record DepartmentScope(string CallerRole, string? Department)
    {
        public bool IsUnrestricted => Department is null;
    }

    /// <summary>As <see cref="ResolveAsync"/>, also working out which department a limited caller is confined to.</summary>
    public static async Task<(DepartmentScope? Scope, Problem? Problem)> ResolveDepartmentAsync(
        Guid actorId, string actorRole, IEngineerRepository engineers, ITeamRepository teams, IRoleAccessResolver resolver,
        CancellationToken ct, string permissionKey = "users.manage")
    {
        var (isOrgWide, problem) = await ResolveAsync(actorId, resolver, ct, permissionKey);
        if (problem is not null)
            return (null, problem);
        if (isOrgWide == true)
            return (new DepartmentScope(actorRole, null), null);

        var actor = await engineers.GetByIdAsync(actorId, ct);
        var team = actor?.TeamId is Guid teamId ? await teams.GetByIdAsync(teamId, ct) : null;
        if (string.IsNullOrWhiteSpace(team?.Department))
            return (null, new Problem("FORBIDDEN",
                "Your account is not in a team with a department, so it cannot manage users. Ask PMO to set it."));

        return (new DepartmentScope(actorRole, team!.Department!.Trim()), null);
    }

    /// <summary>May the caller act on this person at all (role and department)?</summary>
    public static async Task<Problem?> CheckTargetAsync(DepartmentScope scope, Engineer target, ITeamRepository teams, CancellationToken ct)
    {
        if (scope.IsUnrestricted)
            return null;

        if (!Roles.CreatableByDeptHead(scope.CallerRole).Contains(target.Role))
            return new Problem("FORBIDDEN", "You can only manage users with roles in your department.");

        if (target.TeamId is Guid teamId)
        {
            var team = await teams.GetByIdAsync(teamId, ct);
            if (!SameDepartment(scope, team?.Department))
                return new Problem("FORBIDDEN", "That person is in another department.");
        }
        return null;
    }

    /// <summary>May the caller put someone in this team?</summary>
    public static async Task<Problem?> CheckTeamAsync(DepartmentScope scope, Guid teamId, ITeamRepository teams, CancellationToken ct)
    {
        if (scope.IsUnrestricted)
            return null;

        var team = await teams.GetByIdAsync(teamId, ct);
        return team is not null && SameDepartment(scope, team.Department)
            ? null
            : new Problem("FORBIDDEN", "You can only place people in teams of your own department.");
    }

    public static bool SameDepartment(DepartmentScope scope, string? department) =>
        scope.IsUnrestricted
        || string.Equals(scope.Department, department?.Trim(), StringComparison.OrdinalIgnoreCase);
}
