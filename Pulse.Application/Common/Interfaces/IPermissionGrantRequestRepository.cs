using Pulse.Domain.RoleManagement;

namespace Pulse.Application.Common.Interfaces;

public interface IPermissionGrantRequestRepository
{
    Task AddAsync(PermissionGrantRequest request, CancellationToken ct = default);
    Task<PermissionGrantRequest?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<PermissionGrantRequest?> GetPendingAsync(Guid roleId, string permissionKey, CancellationToken ct = default);
    /// <summary>Every pending request in the caller's organization, soonest to expire first.</summary>
    Task<IReadOnlyList<PermissionGrantRequest>> ListPendingAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PermissionGrantRequest>> ListPendingPastExpiryAsync(DateTime asOf, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
