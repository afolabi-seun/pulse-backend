using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class RoleAccessResolver : IRoleAccessResolver
{
    private readonly PulseDbContext _db;

    public RoleAccessResolver(PulseDbContext db) => _db = db;

    public async Task<IReadOnlyDictionary<string, Scope>> ResolveAsync(Guid engineerId, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var activeRoleIds = await _db.RoleAssignments
            .Where(a => a.EngineerId == engineerId && (a.EndDate == null || a.EndDate >= today))
            .Select(a => a.RoleId)
            .ToListAsync(ct);

        if (activeRoleIds.Count == 0)
            return new Dictionary<string, Scope>();

        var roles = await _db.Roles
            .Include(r => r.Permissions)
            .Where(r => activeRoleIds.Contains(r.Id) && r.IsActive)
            .ToListAsync(ct);

        return RolePermissionResolver.Resolve(roles);
    }

    public async Task<IReadOnlySet<string>> GetActiveRoleNamesAsync(Guid engineerId, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var activeRoleIds = await _db.RoleAssignments
            .Where(a => a.EngineerId == engineerId && (a.EndDate == null || a.EndDate >= today))
            .Select(a => a.RoleId)
            .ToListAsync(ct);

        if (activeRoleIds.Count == 0) return new HashSet<string>();

        return (await _db.Roles
                .Where(r => activeRoleIds.Contains(r.Id) && r.IsActive)
                .Select(r => r.Name)
                .ToListAsync(ct))
            .ToHashSet();
    }
}
