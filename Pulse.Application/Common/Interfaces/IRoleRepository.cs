using Pulse.Domain.RoleManagement;

namespace Pulse.Application.Common.Interfaces;

public interface IRoleRepository
{
    Task AddAsync(Role role, CancellationToken ct = default);
    /// <summary>The caller's organization's roles, each with its permission grants.</summary>
    Task<IReadOnlyList<Role>> ListAllAsync(CancellationToken ct = default);
    Task<Role?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
