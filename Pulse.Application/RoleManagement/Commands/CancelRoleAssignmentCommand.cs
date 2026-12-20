using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Common;
using MediatR;

namespace Pulse.Application.RoleManagement.Commands;

public record CancelRoleAssignmentCommand(Guid TargetEngineerId, Guid RequestId, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<bool>>;

public class CancelRoleAssignmentHandler : IRequestHandler<CancelRoleAssignmentCommand, ServiceResult<bool>>
{
    private readonly IRoleAssignmentRequestRepository _requests;
    private readonly IAuditLogRepository _audit;

    public CancelRoleAssignmentHandler(IRoleAssignmentRequestRepository requests, IAuditLogRepository audit)
    {
        _requests = requests;
        _audit = audit;
    }

    public async Task<ServiceResult<bool>> Handle(CancelRoleAssignmentCommand cmd, CancellationToken ct)
    {
        var request = await _requests.GetByIdAsync(cmd.RequestId, ct);
        if (request is null || request.TargetEngineerId != cmd.TargetEngineerId)
            return ServiceResult<bool>.Fail("NOT_FOUND", $"Role request '{cmd.RequestId}' not found.");

        try
        {
            request.Cancel(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _requests.SaveChangesAsync(ct);
        await _audit.LogAsync("USER_ROLE_REQUEST_WITHDRAWN", cmd.ActorId, cmd.IpAddress,
            $"Withdrew the request for role {request.RoleName} for user {request.TargetEngineerId} (request '{request.Id}')", ct);

        return ServiceResult<bool>.Ok(true);
    }
}
