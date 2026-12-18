using Pulse.Application.Common.Interfaces;
using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class RoleAssignmentSync : IRoleAssignmentSync
{
    private readonly PulseDbContext _db;

    public RoleAssignmentSync(PulseDbContext db) => _db = db;

    public async Task EnsureAssignedAsync(Guid engineerId, Guid organizationId, string roleName, Guid? assignedById, DateOnly? endDate = null, CancellationToken ct = default)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Name == roleName && r.IsActive, ct);
        if (role is null)
            return; // unknown/inactive role name — nothing to assign; ResolveAsync(engineerId) then correctly resolves to no permissions

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var alreadyActive = await _db.RoleAssignments
            .AnyAsync(a => a.EngineerId == engineerId && a.RoleId == role.Id && (a.EndDate == null || a.EndDate >= today), ct);
        if (alreadyActive)
            return; // already correctly assigned — leave its existing end date as-is

        _db.RoleAssignments.Add(RoleAssignment.Create(engineerId, role.Id, endDate, assignedById));
        await _db.SaveChangesAsync(ct);
    }

    public async Task EndAssignmentAsync(Guid engineerId, string roleName, CancellationToken ct = default)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Name == roleName, ct);
        if (role is null)
            return;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var active = await _db.RoleAssignments
            .Where(a => a.EngineerId == engineerId && a.RoleId == role.Id && (a.EndDate == null || a.EndDate >= today))
            .ToListAsync(ct);
        if (active.Count == 0)
            return;

        foreach (var assignment in active)
            assignment.SetEndDate(today.AddDays(-1));
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RoleAssignmentDetail>> ListActiveAsync(Guid engineerId, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await _db.RoleAssignments
            .Where(a => a.EngineerId == engineerId && (a.EndDate == null || a.EndDate >= today))
            .Join(_db.Roles, a => a.RoleId, r => r.Id, (a, r) => new { a, r })
            .OrderByDescending(x => x.a.CreatedAt) // newest-first, BEFORE projecting to RoleAssignmentDetail — ordering on a constructed record can't be translated to SQL
            .Select(x => new RoleAssignmentDetail(
                x.a.Id, x.a.EngineerId, x.r.Name, x.r.Description, x.a.EndDate, x.a.AssignedById, x.a.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RoleAssignmentDetail>> ListExpiringOnAsync(DateOnly endDate, CancellationToken ct = default) =>
        await ActiveDetails(a => a.EndDate == endDate && a.ExpiryReminderSentAt == null).ToListAsync(ct);

    public async Task MarkExpiryReminderSentAsync(Guid roleAssignmentId, DateTime at, CancellationToken ct = default)
    {
        var assignment = await _db.RoleAssignments.FirstOrDefaultAsync(a => a.Id == roleAssignmentId, ct);
        if (assignment is null)
            return;

        assignment.MarkExpiryReminderSent(at);
        await _db.SaveChangesAsync(ct);
    }

    private IQueryable<RoleAssignmentDetail> ActiveDetails(System.Linq.Expressions.Expression<Func<RoleAssignment, bool>> predicate) =>
        _db.RoleAssignments
            .Where(predicate)
            .Join(_db.Roles, a => a.RoleId, r => r.Id, (a, r) => new { a, r })
            .Select(x => new RoleAssignmentDetail(
                x.a.Id, x.a.EngineerId, x.r.Name, x.r.Description, x.a.EndDate, x.a.AssignedById, x.a.CreatedAt));
}
