using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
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

    /// <summary>With its permission grants: the role editor changes them, and granting onto a role whose grants
    /// were not loaded would insert a duplicate row.</summary>
    public Task<Role?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        _db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<Role?> GetByNameAsync(string name, CancellationToken ct = default) =>
        _db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Name == name, ct);

    public async Task<IReadOnlyList<Engineer>> ListPermissionHoldersAsync(string permissionKey, Scope scope, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var roleIds = _db.Roles
            .Where(r => r.IsActive && r.Permissions.Any(p => p.PermissionKey == permissionKey && p.Scope == scope))
            .Select(r => r.Id);

        return await _db.Engineers
            .Where(e => e.IsActive && _db.RoleAssignments.Any(a =>
                a.EngineerId == e.Id && roleIds.Contains(a.RoleId) && (a.EndDate == null || a.EndDate >= today)))
            .ToListAsync(ct);
    }

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
