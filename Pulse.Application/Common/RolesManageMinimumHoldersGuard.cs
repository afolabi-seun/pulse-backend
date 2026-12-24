using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;

namespace Pulse.Application.Common;

/// <summary>
/// roles.manage always needs at least 3 active holders, so a second approver is still available when
/// one is away. Guards the role-editing actions that could take it away from everyone who holds a role
/// at once: deactivating the role, revoking the permission from it, or resetting it.
/// </summary>
public static class RolesManageMinimumHoldersGuard
{
    private const int Minimum = 3;

    public record Problem(string Code, string Message);

    /// <summary>A problem if deactivating <paramref name="role"/> would take roles.manage from all its holders
    /// and leave fewer than the minimum. A no-op unless the role grants roles.manage at Organisation scope.</summary>
    public static Task<Problem?> CheckForRoleDeactivationAsync(
        IRoleRepository roles, IEngineerRepository engineers, Role role, CancellationToken ct) =>
        role.Permissions.Any(p => p.PermissionKey == "roles.manage" && p.Scope >= Scope.Organisation)
            ? CheckLossAsync(roles, engineers, role.Name,
                "This would leave roles.manage with fewer than 3 active holders. Grant it to someone else before deactivating this role.", ct)
            : Task.FromResult<Problem?>(null);

    /// <summary>A problem if revoking <paramref name="permissionKey"/> at <paramref name="scope"/> from
    /// <paramref name="role"/> would take roles.manage from all its holders and leave fewer than the minimum.</summary>
    public static Task<Problem?> CheckForGrantRevocationAsync(
        IRoleRepository roles, IEngineerRepository engineers, Role role, string permissionKey, Scope scope, CancellationToken ct) =>
        permissionKey == "roles.manage" && scope >= Scope.Organisation
            ? CheckLossAsync(roles, engineers, role.Name,
                "This would leave roles.manage with fewer than 3 active holders. Grant it to someone else before revoking this.", ct)
            : Task.FromResult<Problem?>(null);

    private static async Task<Problem?> CheckLossAsync(
        IRoleRepository roles, IEngineerRepository engineers, string roleName, string message, CancellationToken ct)
    {
        var allHolders = await roles.ListPermissionHoldersAsync("roles.manage", Scope.Organisation, ct);
        var roleHolders = await engineers.ListByRoleAsync(roleName, ct);

        return allHolders.Count - roleHolders.Count < Minimum
            ? new Problem("BUSINESS_RULE_VIOLATION", message)
            : null;
    }
}
