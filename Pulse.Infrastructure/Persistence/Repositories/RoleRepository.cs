using Pulse.Application.Common.Interfaces;
using Pulse.Domain.RoleManagement;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class RoleRepository : IRoleRepository
{
    private readonly PulseDbContext _db;

    public RoleRepository(PulseDbContext db) => _db = db;

    public async Task AddAsync(Role role, CancellationToken ct = default) =>
        await _db.Roles.AddAsync(role, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
