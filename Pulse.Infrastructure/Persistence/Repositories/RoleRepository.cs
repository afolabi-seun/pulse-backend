using Pulse.Application.Common.Interfaces;
using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class RoleRepository : IRoleRepository
{
    private readonly PulseDbContext _db;

    public RoleRepository(PulseDbContext db) => _db = db;

    public async Task AddAsync(Role role, CancellationToken ct = default) =>
        await _db.Roles.AddAsync(role, ct);

    public async Task<IReadOnlyList<Role>> ListAllAsync(CancellationToken ct = default) =>
        await _db.Roles.Include(r => r.Permissions).ToListAsync(ct);

    public Task<Role?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        _db.Roles.FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
