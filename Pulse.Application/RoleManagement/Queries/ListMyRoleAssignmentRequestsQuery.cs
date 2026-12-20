using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.RoleManagement.Queries;

public record MyRoleAssignmentRequestDto(Guid Id, string RoleName, DateOnly? EndDate, DateTime ExpiresAt);

/// <summary>The roles the caller has asked to give one person that are still waiting, so they can see
/// and withdraw them without needing the Approvals screen.</summary>
public record ListMyRoleAssignmentRequestsQuery(Guid TargetEngineerId, Guid ActorId)
    : IRequest<ServiceResult<IReadOnlyList<MyRoleAssignmentRequestDto>>>;

public class ListMyRoleAssignmentRequestsHandler
    : IRequestHandler<ListMyRoleAssignmentRequestsQuery, ServiceResult<IReadOnlyList<MyRoleAssignmentRequestDto>>>
{
    private readonly IRoleAssignmentRequestRepository _requests;

    public ListMyRoleAssignmentRequestsHandler(IRoleAssignmentRequestRepository requests) => _requests = requests;

    public async Task<ServiceResult<IReadOnlyList<MyRoleAssignmentRequestDto>>> Handle(
        ListMyRoleAssignmentRequestsQuery query, CancellationToken ct)
    {
        IReadOnlyList<MyRoleAssignmentRequestDto> mine = (await _requests.ListPendingAsync(ct))
            .Where(r => r.TargetEngineerId == query.TargetEngineerId && r.RequestedById == query.ActorId
                && r.ExpiresAt > DateTime.UtcNow)
            .Select(r => new MyRoleAssignmentRequestDto(r.Id, r.RoleName, r.EndDate, r.ExpiresAt))
            .ToList();

        return ServiceResult<IReadOnlyList<MyRoleAssignmentRequestDto>>.Ok(mine);
    }
}
