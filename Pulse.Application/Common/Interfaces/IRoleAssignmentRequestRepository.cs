using Pulse.Domain.RoleManagement;

namespace Pulse.Application.Common.Interfaces;

public interface IRoleAssignmentRequestRepository
{
    Task AddAsync(RoleAssignmentRequest request, CancellationToken ct = default);
    Task<RoleAssignmentRequest?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<RoleAssignmentRequest?> GetPendingAsync(Guid targetEngineerId, string roleName, CancellationToken ct = default);
    Task<IReadOnlyList<RoleAssignmentRequest>> ListPendingAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RoleAssignmentRequest>> ListPendingPastExpiryAsync(DateTime asOf, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
