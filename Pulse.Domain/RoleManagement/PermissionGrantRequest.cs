using Pulse.Domain.Common;
using Pulse.Domain.Permissions;

namespace Pulse.Domain.RoleManagement;

public enum GrantRequestStatus { Pending, Approved, Rejected, Expired }

/// <summary>
/// A request to give a Protected-tier permission to a role. It takes effect only once someone other than
/// the requester approves it. Standard-tier grants never go through this (they apply at once), and
/// Locked-tier grants are refused outright. Reached through its role for tenancy, so it carries no
/// organization id of its own — the same shape as <see cref="RolePermissionGrant"/>.
/// </summary>
public class PermissionGrantRequest : Entity
{
    public Guid RoleId { get; private set; }
    public string PermissionKey { get; private set; } = string.Empty;
    public Scope Scope { get; private set; }
    public Guid RequestedById { get; private set; }
    public GrantRequestStatus Status { get; private set; } = GrantRequestStatus.Pending;
    public DateTime ExpiresAt { get; private set; }
    public Guid? DecidedById { get; private set; }
    public DateTime? DecidedAt { get; private set; }
    public string? RejectionReason { get; private set; }

    private PermissionGrantRequest() { }

    public static PermissionGrantRequest Create(Guid roleId, string permissionKey, Scope scope, Guid requestedById, int expiryDays = 7) =>
        new()
        {
            RoleId = roleId,
            PermissionKey = permissionKey,
            Scope = scope,
            RequestedById = requestedById,
            ExpiresAt = DateTime.UtcNow.AddDays(expiryDays),
        };

    /// <summary>The requester can never approve their own request: the point is a second person's sign-off.</summary>
    public void Approve(Guid approvedById)
    {
        if (Status != GrantRequestStatus.Pending)
            throw new DomainException("This request is no longer pending, so you cannot approve it.");
        if (approvedById == RequestedById)
            throw new DomainException("The requester cannot approve their own request.");

        Status = GrantRequestStatus.Approved;
        DecidedById = approvedById;
        DecidedAt = DateTime.UtcNow;
    }

    /// <summary>Self-rejection is blocked too, otherwise a requester could cancel and resubmit at will.</summary>
    public void Reject(Guid rejectedById, string? reason)
    {
        if (Status != GrantRequestStatus.Pending)
            throw new DomainException("This request is no longer pending, so you cannot reject it.");
        if (rejectedById == RequestedById)
            throw new DomainException("The requester cannot reject their own request.");

        Status = GrantRequestStatus.Rejected;
        DecidedById = rejectedById;
        DecidedAt = DateTime.UtcNow;
        RejectionReason = reason;
    }

    /// <summary>Called by the expiry job once <see cref="ExpiresAt"/> passes unanswered. A system
    /// transition, not a person's decision, so <see cref="DecidedById"/> stays null.</summary>
    public void Expire(DateTime now)
    {
        if (Status != GrantRequestStatus.Pending)
            throw new DomainException("Only a pending request can expire.");

        Status = GrantRequestStatus.Expired;
        DecidedAt = now;
    }
}
