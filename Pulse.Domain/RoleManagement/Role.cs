using Pulse.Domain.Common;
using Pulse.Domain.Organizations;
using Pulse.Domain.Permissions;

namespace Pulse.Domain.RoleManagement;

/// <summary>
/// RBAC port (Cadence.Domain.RoleManagement.Role): "a name, a description, an active flag, and a
/// list of permissions, each with one scope." Unlike Cadence, which is single-tenant, a Role here
/// belongs to exactly one <see cref="Organization"/> — each org gets its own independently editable
/// copy of the starter roles (see RoleCatalogSeed), not a single shared taxonomy. A starter role is
/// one of the ~17 roles every organization is provisioned with, carried over with exactly its
/// Cadence-equivalent access — editable and resettable to its original definition (reset not modeled
/// yet, same as Cadence), but never deletable.
/// </summary>
public class Role : Entity
{
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public bool IsStarterRole { get; private set; }
    public bool IsActive { get; private set; } = true;
    /// <summary>Whether a department head (not just an organisation-wide admin) may give this role out
    /// — only to people in their own department, enforced by whoever assigns roles, not by this flag.</summary>
    public bool AssignableByDepartmentHeads { get; private set; }
    /// <summary>Owning organization — always required; see RoleCatalogSeed for how a new org gets its
    /// starter rows, and CreateOrganizationHandler for where that happens.</summary>
    public Guid OrganizationId { get; private set; } = Organization.DefaultId;

    private readonly List<RolePermissionGrant> _permissions = [];
    public IReadOnlyList<RolePermissionGrant> Permissions => _permissions;

    private Role() { }

    public static Role Create(string name, Guid organizationId, string? description = null,
        bool isStarterRole = false, bool assignableByDepartmentHeads = false) =>
        new()
        {
            Name = name.Trim(),
            OrganizationId = organizationId,
            Description = description,
            IsStarterRole = isStarterRole,
            AssignableByDepartmentHeads = assignableByDepartmentHeads,
        };

    public void Update(string name, string? description)
    {
        Name = name.Trim();
        Description = description;
    }

    public void Deactivate() => IsActive = false;
    public void Reactivate() => IsActive = true;

    /// <summary>Grants permissionKey at scope, replacing any existing grant of the same key (a role
    /// never holds the same permission at two scopes at once).</summary>
    public void Grant(string permissionKey, Scope scope)
    {
        // Changing an existing grant's scope in place: removing it and adding a new row would make the
        // database insert the new one before deleting the old, breaking the one-row-per-permission index.
        var existing = _permissions.FirstOrDefault(p => p.PermissionKey == permissionKey);
        if (existing is not null)
            existing.ChangeScope(scope);
        else
            _permissions.Add(RolePermissionGrant.Create(Id, permissionKey, scope));
    }

    public void Revoke(string permissionKey) => _permissions.RemoveAll(p => p.PermissionKey == permissionKey);
}
