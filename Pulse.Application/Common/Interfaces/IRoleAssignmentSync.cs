namespace Pulse.Application.Common.Interfaces;

/// <summary>
/// RBAC port: keeps an engineer's RoleAssignment record(s) in step with their single Engineer.Role
/// string, so IRoleAccessResolver.ResolveAsync always reflects "today's access." Call this wherever
/// Engineer.Role is set or changed — Engineer.Create, UpdateRole — not just where a user is first
/// created, or a later role change would leave the engineer resolving permissions for a role they no
/// longer hold.
///
/// Unlike Cadence (single-tenant, role names are globally unique), <paramref name="organizationId"/>
/// is required here: Role names are unique only PER organization, and the caller — an unauthenticated
/// bootstrap, an operator creating another org's first Head, or an ambient request — can't always be
/// trusted to supply the right org via EF's query filter alone. Passing the engineer's own
/// OrganizationId explicitly (which every caller already has, having just created or loaded that
/// engineer) resolves the role within the correct organization regardless of ambient context.
///
/// Gives an engineer only one active assignment at a time (multiple simultaneous roles per person is
/// a later phase, same as Cadence's RB-04 note): a new one ends any other currently-active assignment
/// for that engineer first, rather than adding a second simultaneous one.
/// </summary>
public interface IRoleAssignmentSync
{
    Task EnsureAssignedAsync(Guid engineerId, Guid organizationId, string roleName, Guid? assignedById, CancellationToken ct = default);
}
