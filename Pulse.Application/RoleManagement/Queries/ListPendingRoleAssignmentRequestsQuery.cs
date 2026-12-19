using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.RoleManagement.Queries;

public record PendingRoleAssignmentRequestDto(
    Guid Id, Guid TargetEngineerId, string TargetName, string RoleName, DateOnly? EndDate,
    Guid RequestedById, string RequestedByName, DateTime ExpiresAt);

public record ListPendingRoleAssignmentRequestsQuery : IRequest<ServiceResult<IReadOnlyList<PendingRoleAssignmentRequestDto>>>;

public class ListPendingRoleAssignmentRequestsHandler
    : IRequestHandler<ListPendingRoleAssignmentRequestsQuery, ServiceResult<IReadOnlyList<PendingRoleAssignmentRequestDto>>>
{
    private readonly IRoleAssignmentRequestRepository _requests;
    private readonly IEngineerRepository _engineers;

    public ListPendingRoleAssignmentRequestsHandler(IRoleAssignmentRequestRepository requests, IEngineerRepository engineers)
    {
        _requests = requests;
        _engineers = engineers;
    }

    public async Task<ServiceResult<IReadOnlyList<PendingRoleAssignmentRequestDto>>> Handle(
        ListPendingRoleAssignmentRequestsQuery query, CancellationToken ct)
    {
        var dtos = new List<PendingRoleAssignmentRequestDto>();
        foreach (var r in await _requests.ListPendingAsync(ct))
        {
            var target = await _engineers.GetByIdAsync(r.TargetEngineerId, ct);
            var requester = await _engineers.GetByIdAsync(r.RequestedById, ct);
            dtos.Add(new(r.Id, r.TargetEngineerId, target?.Name ?? "Unknown", r.RoleName, r.EndDate,
                r.RequestedById, requester?.Name ?? "Unknown", r.ExpiresAt));
        }

        return ServiceResult<IReadOnlyList<PendingRoleAssignmentRequestDto>>.Ok(dtos);
    }
}
