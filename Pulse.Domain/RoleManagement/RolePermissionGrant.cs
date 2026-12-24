using Pulse.Domain.Permissions;

namespace Pulse.Domain.RoleManagement;

/// <summary>One permission this role grants, at the given scope. A role never grants the same
/// permission key twice at different scopes — Role.Grant() replaces, it doesn't add a second row.</summary>
public class RolePermissionGrant
{
    public Guid Id { get; private set; } // EF Core generates via ValueGeneratedOnAdd
    public Guid RoleId { get; private set; }
    public string PermissionKey { get; private set; } = string.Empty;
    public Scope Scope { get; private set; }

    private RolePermissionGrant() { }

    public static RolePermissionGrant Create(Guid roleId, string permissionKey, Scope scope) =>
        new() { RoleId = roleId, PermissionKey = permissionKey, Scope = scope };

    public void ChangeScope(Scope scope) => Scope = scope;
}
