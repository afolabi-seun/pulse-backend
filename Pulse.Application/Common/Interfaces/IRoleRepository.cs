using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;

namespace Pulse.Application.Common.Interfaces;

public interface IRoleRepository
{
    Task AddAsync(Role role, CancellationToken ct = default);
    /// <summary>The caller's organization's roles, each with its permission grants.</summary>
    Task<IReadOnlyList<Role>> ListAllAsync(CancellationToken ct = default);
    Task<Role?> GetByIdAsync(Guid id, CancellationToken ct = default);
    /// <summary>The caller's organization's role of this name, with its permission grants.</summary>
    Task<Role?> GetByNameAsync(string name, CancellationToken ct = default);
    /// <summary>Active people who hold the permission at this scope through a role assignment in force today.</summary>
    Task<IReadOnlyList<Engineer>> ListPermissionHoldersAsync(string permissionKey, Scope scope, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
