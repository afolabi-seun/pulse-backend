using Pulse.Domain.RoleManagement;

namespace Pulse.Application.Common;

/// <summary>
/// Nobody can change a role they hold. Role assignments already protect themselves the same way
/// (GiveRole/RemoveRole compare people); this guards a role's own definition — name, description,
/// active state and permission grants — so it compares the actor's FULL set of active role names
/// against the role's name, not just their primary role. Someone who holds a role as a second role
/// could otherwise edit it unnoticed.
/// </summary>
public static class RoleSelfChangeGuard
{
    public record Problem(string Code, string Message);

    public static Problem? Check(IReadOnlySet<string> actorRoles, Role role) =>
        actorRoles.Contains(role.Name)
            ? new Problem("FORBIDDEN", "You cannot change a role you hold.")
            : null;
}
