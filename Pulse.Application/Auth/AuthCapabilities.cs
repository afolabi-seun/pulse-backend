using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;

namespace Pulse.Application.Auth;

/// <summary>The capabilities sent to the screen. They follow the primary role, except Directives: someone
/// can be given a directive through any role they hold, so they must be able to open it through any role.</summary>
public static class AuthCapabilities
{
    private static readonly string[] FromAnyRole =
        [CapabilityRegistry.DirectivesAccess, CapabilityRegistry.DirectivesAssignDepartments];

    public static async Task<IReadOnlyList<string>> ForAsync(Engineer engineer, IRoleAccessResolver roleAccess, CancellationToken ct)
    {
        var activeRoles = await roleAccess.GetActiveRoleNamesAsync(engineer.Id, ct);
        var extra = FromAnyRole.Where(key => activeRoles.Any(CapabilityRegistry.All[key].AllowedRoles.Contains));

        return CapabilityRegistry.ResolveFor(engineer.Role).Union(extra).ToList();
    }
}
