using Pulse.Application.Common.Interfaces;
using Pulse.Application.Auth;
using Pulse.Domain.RoleManagement;

namespace Pulse.Application.RoleManagement;

// Scope is sent as its name ("Own"/"Team"/...): the API has no string-enum JSON converter.
public record RolePermissionDto(string PermissionKey, string Description, string Area, string Scope)
{
    public static RolePermissionDto From(RolePermissionGrant grant) =>
        PermissionCatalog.All.TryGetValue(grant.PermissionKey, out var permission)
            ? new(grant.PermissionKey, permission.Description, permission.Area, grant.Scope.ToString())
            : new(grant.PermissionKey, grant.PermissionKey, "Uncatalogued", grant.Scope.ToString());
}

public record RoleDto(
    Guid Id,
    string Name,
    string? Description,
    bool IsActive,
    bool IsStarterRole,
    IReadOnlyList<RolePermissionDto> Permissions,
    int HolderCount,
    // Permissions a reset or save has put up for a second person's approval instead of applying.
    IReadOnlyList<string>? PermissionsAwaitingApproval = null)
{
    public static RoleDto From(Role role, int holderCount) => new(
        role.Id, role.Name, role.Description, role.IsActive, role.IsStarterRole,
        role.Permissions.Select(RolePermissionDto.From).OrderBy(p => p.Area).ThenBy(p => p.PermissionKey).ToList(),
        holderCount);

    /// <summary>The role as it is now, with its current holder count.</summary>
    public static async Task<RoleDto> ForAsync(Role role, IEngineerRepository engineers, CancellationToken ct) =>
        From(role, (await engineers.ListByRoleAsync(role.Name, ct)).Count);
}
