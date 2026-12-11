using Pulse.Domain.RoleManagement;

namespace Pulse.Application.Common.Interfaces;

public interface IRoleRepository
{
    Task AddAsync(Role role, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
