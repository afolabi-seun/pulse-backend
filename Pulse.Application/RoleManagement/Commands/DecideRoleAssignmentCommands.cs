using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Common;
using MediatR;

namespace Pulse.Application.RoleManagement.Commands;

public record ApproveRoleAssignmentCommand(Guid RequestId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<bool>>;

public record RejectRoleAssignmentCommand(Guid RequestId, string? Reason, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<bool>>;

public class ApproveRoleAssignmentHandler : IRequestHandler<ApproveRoleAssignmentCommand, ServiceResult<bool>>
{
    private readonly IRoleAssignmentRequestRepository _requests;
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAssignmentSync _roleAssignments;
    private readonly IAuditLogRepository _audit;
    private readonly IRealtimeNotifier _realtime;
    private readonly RoleAssignmentRequestNotifier _notifier;

    public ApproveRoleAssignmentHandler(
        IRoleAssignmentRequestRepository requests, IEngineerRepository engineers, IRoleAssignmentSync roleAssignments,
        IAuditLogRepository audit, IRealtimeNotifier realtime, RoleAssignmentRequestNotifier notifier)
    {
        _requests = requests;
        _engineers = engineers;
        _roleAssignments = roleAssignments;
        _audit = audit;
        _realtime = realtime;
        _notifier = notifier;
    }

    public async Task<ServiceResult<bool>> Handle(ApproveRoleAssignmentCommand cmd, CancellationToken ct)
    {
        var request = await _requests.GetByIdAsync(cmd.RequestId, ct);
        if (request is null)
            return ServiceResult<bool>.Fail("NOT_FOUND", $"Role request '{cmd.RequestId}' not found.");
        if (request.ExpiresAt <= DateTime.UtcNow)
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION", "This request has expired. Ask again.");

        var engineer = await _engineers.GetByIdAsync(request.TargetEngineerId, ct);
        if (engineer is null || !engineer.IsActive)
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION", "This person's account is no longer active.");
        if (request.EndDate is DateOnly end && end < DateOnly.FromDateTime(DateTime.UtcNow))
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION", "The requested end date has passed. Reject this and ask again.");

        try
        {
            request.Approve(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _roleAssignments.EnsureAssignedAsync(engineer.Id, engineer.OrganizationId, request.RoleName, request.RequestedById, request.EndDate, ct);
        engineer.UpdateRole(request.RoleName);
        await _requests.SaveChangesAsync(ct);

        await _audit.LogAsync("USER_ROLE_GIVEN", cmd.ActorId, cmd.IpAddress,
            $"Approved role {request.RoleName} for user {engineer.Id}, requested by {request.RequestedById} (request '{request.Id}')", ct);
        await _realtime.SendRoleChangedAsync(engineer.Id, ct);
        await _notifier.ApprovedAsync(request, ct);

        return ServiceResult<bool>.Ok(true);
    }
}

public class RejectRoleAssignmentHandler : IRequestHandler<RejectRoleAssignmentCommand, ServiceResult<bool>>
{
    private readonly IRoleAssignmentRequestRepository _requests;
    private readonly IAuditLogRepository _audit;
    private readonly RoleAssignmentRequestNotifier _notifier;

    public RejectRoleAssignmentHandler(
        IRoleAssignmentRequestRepository requests, IAuditLogRepository audit, RoleAssignmentRequestNotifier notifier)
    {
        _requests = requests;
        _audit = audit;
        _notifier = notifier;
    }

    public async Task<ServiceResult<bool>> Handle(RejectRoleAssignmentCommand cmd, CancellationToken ct)
    {
        var request = await _requests.GetByIdAsync(cmd.RequestId, ct);
        if (request is null)
            return ServiceResult<bool>.Fail("NOT_FOUND", $"Role request '{cmd.RequestId}' not found.");

        try
        {
            request.Reject(cmd.ActorId, cmd.Reason);
        }
        catch (DomainException ex)
        {
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _requests.SaveChangesAsync(ct);
        await _audit.LogAsync("USER_ROLE_REQUEST_REJECTED", cmd.ActorId, cmd.IpAddress,
            $"Rejected role {request.RoleName} for user {request.TargetEngineerId} (request '{request.Id}')", ct);
        await _notifier.RejectedAsync(request, ct);

        return ServiceResult<bool>.Ok(true);
    }
}
