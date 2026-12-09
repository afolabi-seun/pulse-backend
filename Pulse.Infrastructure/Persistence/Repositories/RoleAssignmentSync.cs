using Pulse.Application.Common.Interfaces;
using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class RoleAssignmentSync : IRoleAssignmentSync
{
    private readonly PulseDbContext _db;

    public RoleAssignmentSync(PulseDbContext db) => _db = db;

    public async Task EnsureAssignedAsync(Guid engineerId, Guid organizationId, string roleName, Guid? assignedById, CancellationToken ct = default)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Name == roleName && r.IsActive, ct);
        if (role is null)
            return; // unknown/inactive role name — nothing to assign; ResolveAsync(engineerId) then correctly resolves to no permissions

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var active = await _db.RoleAssignments
            .Where(a => a.EngineerId == engineerId && (a.EndDate == null || a.EndDate >= today))
            .ToListAsync(ct);

        if (active.Any(a => a.RoleId == role.Id))
            return; // already correctly assigned

        foreach (var stale in active)
            stale.SetEndDate(today.AddDays(-1));

        _db.RoleAssignments.Add(RoleAssignment.Create(engineerId, role.Id, endDate: null, assignedById));
        await _db.SaveChangesAsync(ct);
    }
}
