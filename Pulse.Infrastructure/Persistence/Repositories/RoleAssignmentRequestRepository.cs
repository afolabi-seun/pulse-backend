using Pulse.Application.Common.Interfaces;
using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class RoleAssignmentRequestRepository : IRoleAssignmentRequestRepository
{
    private readonly PulseDbContext _db;

    public RoleAssignmentRequestRepository(PulseDbContext db) => _db = db;

    public async Task AddAsync(RoleAssignmentRequest request, CancellationToken ct = default) =>
        await _db.RoleAssignmentRequests.AddAsync(request, ct);

    public async Task<RoleAssignmentRequest?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await _db.RoleAssignmentRequests.FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<RoleAssignmentRequest?> GetPendingAsync(Guid targetEngineerId, string roleName, CancellationToken ct = default) =>
        await _db.RoleAssignmentRequests.FirstOrDefaultAsync(
            r => r.TargetEngineerId == targetEngineerId && r.RoleName == roleName && r.Status == RoleRequestStatus.Pending, ct);

    public async Task<IReadOnlyList<RoleAssignmentRequest>> ListPendingAsync(CancellationToken ct = default) =>
        await _db.RoleAssignmentRequests.Where(r => r.Status == RoleRequestStatus.Pending).OrderBy(r => r.ExpiresAt).ToListAsync(ct);

    public async Task<IReadOnlyList<RoleAssignmentRequest>> ListPendingPastExpiryAsync(DateTime asOf, CancellationToken ct = default) =>
        await _db.RoleAssignmentRequests.Where(r => r.Status == RoleRequestStatus.Pending && r.ExpiresAt <= asOf).ToListAsync(ct);

    public async Task SaveChangesAsync(CancellationToken ct = default) =>
        await _db.SaveChangesAsync(ct);
}
