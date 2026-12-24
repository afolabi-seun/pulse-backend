using Pulse.Application.Common.Interfaces;
using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class PermissionGrantRequestRepository : IPermissionGrantRequestRepository
{
    private readonly PulseDbContext _db;

    public PermissionGrantRequestRepository(PulseDbContext db) => _db = db;

    public async Task AddAsync(PermissionGrantRequest request, CancellationToken ct = default) =>
        await _db.PermissionGrantRequests.AddAsync(request, ct);

    public async Task<PermissionGrantRequest?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await _db.PermissionGrantRequests.FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<PermissionGrantRequest?> GetPendingAsync(Guid roleId, string permissionKey, CancellationToken ct = default) =>
        await _db.PermissionGrantRequests.FirstOrDefaultAsync(
            r => r.RoleId == roleId && r.PermissionKey == permissionKey && r.Status == GrantRequestStatus.Pending, ct);

    public async Task<IReadOnlyList<PermissionGrantRequest>> ListPendingAsync(CancellationToken ct = default) =>
        await _db.PermissionGrantRequests.Where(r => r.Status == GrantRequestStatus.Pending).OrderBy(r => r.ExpiresAt).ToListAsync(ct);

    public async Task<IReadOnlyList<PermissionGrantRequest>> ListPendingPastExpiryAsync(DateTime asOf, CancellationToken ct = default) =>
        await _db.PermissionGrantRequests.Where(r => r.Status == GrantRequestStatus.Pending && r.ExpiresAt <= asOf).ToListAsync(ct);

    public async Task SaveChangesAsync(CancellationToken ct = default) =>
        await _db.SaveChangesAsync(ct);
}
