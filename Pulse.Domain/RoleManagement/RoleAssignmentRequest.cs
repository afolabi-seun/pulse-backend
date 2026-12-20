using Pulse.Domain.Common;

namespace Pulse.Domain.RoleManagement;

public enum RoleRequestStatus { Pending, Approved, Rejected, Expired, Cancelled }

/// <summary>A request to give a sensitive role to a person. It takes effect only once someone who is
/// neither the requester nor the person receiving it approves it.
/// Reached through the target engineer for tenancy (like RoleAssignment), so it carries no organization id.
/// </summary>
public class RoleAssignmentRequest : Entity
{
    public Guid TargetEngineerId { get; private set; }
    public string RoleName { get; private set; } = string.Empty;
    public DateOnly? EndDate { get; private set; }
    public Guid RequestedById { get; private set; }
    public RoleRequestStatus Status { get; private set; } = RoleRequestStatus.Pending;
    public DateTime ExpiresAt { get; private set; }
    public Guid? DecidedById { get; private set; }
    public DateTime? DecidedAt { get; private set; }
    public string? RejectionReason { get; private set; }

    private RoleAssignmentRequest() { }

    public static RoleAssignmentRequest Create(Guid targetEngineerId, string roleName, DateOnly? endDate, Guid requestedById, int expiryDays = 7) =>
        new()
        {
            TargetEngineerId = targetEngineerId,
            RoleName = roleName,
            EndDate = endDate,
            RequestedById = requestedById,
            ExpiresAt = DateTime.UtcNow.AddDays(expiryDays),
        };

    public void Approve(Guid approvedById)
    {
        EnsureDecidableBy(approvedById, "approve");
        Status = RoleRequestStatus.Approved;
        DecidedById = approvedById;
        DecidedAt = DateTime.UtcNow;
    }

    public void Reject(Guid rejectedById, string? reason)
    {
        EnsureDecidableBy(rejectedById, "reject");
        Status = RoleRequestStatus.Rejected;
        DecidedById = rejectedById;
        DecidedAt = DateTime.UtcNow;
        RejectionReason = reason;
    }

    /// <summary>The requester takes the request back before anyone has decided it.</summary>
    public void Cancel(Guid actorId)
    {
        if (actorId != RequestedById)
            throw new DomainException("Only the person who asked for this role can withdraw the request.");

        Supersede();
    }

    /// <summary>Closes a pending request because a newer one for the same role replaces it.</summary>
    public void Supersede()
    {
        if (Status != RoleRequestStatus.Pending)
            throw new DomainException("This request is no longer pending.");

        Status = RoleRequestStatus.Cancelled;
        DecidedAt = DateTime.UtcNow;
    }

    public void Expire(DateTime now)
    {
        if (Status != RoleRequestStatus.Pending)
            throw new DomainException("Only a pending request can expire.");

        Status = RoleRequestStatus.Expired;
        DecidedAt = now;
    }

    private void EnsureDecidableBy(Guid actorId, string verb)
    {
        if (Status != RoleRequestStatus.Pending)
            throw new DomainException($"This request is no longer pending, so you cannot {verb} it.");
        if (actorId == RequestedById)
            throw new DomainException($"The requester cannot {verb} their own request.");
        if (actorId == TargetEngineerId)
            throw new DomainException($"You cannot {verb} a request to give yourself a role.");
    }
}
