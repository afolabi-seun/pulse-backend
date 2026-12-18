using Pulse.Domain.Common;

namespace Pulse.Domain.RoleManagement;

/// <summary>
/// RBAC port (RB-04): "links a person to a role, with an optional end date." A person can hold
/// several — RolePermissionResolver unions every currently-active one's grants, at the widest scope
/// any of them grants a given permission. No OrganizationId of its own: both EngineerId and RoleId
/// already belong to the same organization by construction (RoleAssignmentSync.EnsureAssignedAsync
/// resolves the Role within the engineer's own org explicitly), so this is filtered "through an
/// engineer" the same way CheckIn/TimeEntry are.
/// </summary>
public class RoleAssignment : Entity
{
    public Guid EngineerId { get; private set; }
    public Guid RoleId { get; private set; }
    /// <summary>The last day this assignment grants access, inclusive. Null means no expiry.</summary>
    public DateOnly? EndDate { get; private set; }
    public Guid? AssignedById { get; private set; }
    /// <summary>RB-05: set once RoleAssignmentExpiryReminderJob has sent the 3-day warning, so it's
    /// never sent twice - same single-timestamp idempotency shape as other reminder fields in this
    /// codebase.</summary>
    public DateTime? ExpiryReminderSentAt { get; private set; }

    private RoleAssignment() { }

    public static RoleAssignment Create(Guid engineerId, Guid roleId, DateOnly? endDate = null, Guid? assignedById = null) =>
        new() { EngineerId = engineerId, RoleId = roleId, EndDate = endDate, AssignedById = assignedById };

    public void SetEndDate(DateOnly? endDate) => EndDate = endDate;

    public void MarkExpiryReminderSent(DateTime at) => ExpiryReminderSentAt = at;

    /// <summary>True while this assignment still grants access — no end date, or today is on or
    /// before it.</summary>
    public bool IsActiveOn(DateOnly today) => EndDate is null || today <= EndDate;
}
