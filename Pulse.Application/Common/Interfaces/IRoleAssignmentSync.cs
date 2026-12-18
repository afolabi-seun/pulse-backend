namespace Pulse.Application.Common.Interfaces;

/// <summary>RB-04/RB-05: a role an engineer currently or formerly held, with enough about it to show
/// in a "roles held" list or drive the expiry-reminder job — the role's name and description, its end
/// date (null means no expiry), who assigned it, and when.</summary>
public record RoleAssignmentDetail(
    Guid Id, Guid EngineerId, string RoleName, string? RoleDescription,
    DateOnly? EndDate, Guid? AssignedById, DateTime CreatedAt);

/// <summary>
/// Keeps an engineer's RoleAssignment row(s) in step with role give/remove commands, so
/// IRoleAccessResolver's real, per-engineer ResolveAsync(Guid, ...) always reflects "today's access."
///
/// RB-04 (a person can hold several roles at once): <see cref="EnsureAssignedAsync"/> is purely
/// additive — it no longer ends any other active assignment first (that was this port's own
/// deliberate single-role-only Phase 1/2 behavior, now replaced). <see cref="EndAssignmentAsync"/>
/// ends one specific role's assignment (sets its end date to yesterday) without touching any other
/// role the engineer holds — the write side of RemoveRoleCommand.
///
/// Unlike Cadence (single-tenant, role names are globally unique), <paramref name="organizationId"/>
/// is required on <see cref="EnsureAssignedAsync"/>: Role names are unique only PER organization, and
/// the caller — an unauthenticated bootstrap, an operator creating another org's first Head, or an
/// ambient request — can't always be trusted to supply the right org via EF's query filter alone.
/// </summary>
public interface IRoleAssignmentSync
{
    /// <summary>Adds a new active assignment of <paramref name="roleName"/> (resolved within
    /// <paramref name="organizationId"/>) for <paramref name="engineerId"/>, optionally ending on
    /// <paramref name="endDate"/> (RB-05). A no-op if the role name is unknown/inactive in that
    /// organization, or the engineer already holds an active assignment of it — giving a role someone
    /// already has never touches its existing end date.</summary>
    Task EnsureAssignedAsync(Guid engineerId, Guid organizationId, string roleName, Guid? assignedById, DateOnly? endDate = null, CancellationToken ct = default);

    /// <summary>Ends the engineer's current active assignment of <paramref name="roleName"/> (sets its
    /// end date to yesterday) — every other role they hold is untouched. A no-op if they don't
    /// currently hold it.</summary>
    Task EndAssignmentAsync(Guid engineerId, string roleName, CancellationToken ct = default);

    /// <summary>Every currently-active assignment for this engineer, newest first.</summary>
    Task<IReadOnlyList<RoleAssignmentDetail>> ListActiveAsync(Guid engineerId, CancellationToken ct = default);

    /// <summary>Every active, end-dated assignment whose end date is exactly <paramref name="endDate"/>
    /// and whose 3-day reminder hasn't been sent yet — RoleAssignmentExpiryReminderJob's query.</summary>
    Task<IReadOnlyList<RoleAssignmentDetail>> ListExpiringOnAsync(DateOnly endDate, CancellationToken ct = default);

    Task MarkExpiryReminderSentAsync(Guid roleAssignmentId, DateTime at, CancellationToken ct = default);
}
