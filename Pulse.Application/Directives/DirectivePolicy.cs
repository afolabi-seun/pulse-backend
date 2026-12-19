using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Directives;
using Pulse.Domain.Permissions;

namespace Pulse.Application.Directives;

/// <summary>Who may act on a directive's own status/edit workflow — data-driven, same shape as
/// Pulse.Application.Tasks.PrApprovalPolicy: the assigner (DR-06's edit/reassign/cancel/answer),
/// or the "assignee side" (DR-04/05's accept/clarify/mark-in-progress/mark-done) — a peer assignee
/// for a peer-assigned directive, or the target department's named head for a department-assigned
/// one. Controller actions built on this check carry no [RequiresPermission] attribute, the same
/// deliberate omission TasksController's PR-approval actions use ("Authorization is data-driven...
/// not a fixed role list").</summary>
public static class DirectivePolicy
{
    public static bool IsAssigner(Directive directive, Guid actorId) => directive.AssignedByEngineerId == actorId;

    public static async Task<bool> IsAssigneeSideAsync(
        Directive directive, Guid actorId, IDepartmentRepository departments, CancellationToken ct)
    {
        if (directive.AssignedToEngineerId is Guid peerId)
            return peerId == actorId;

        if (directive.AssignedToDepartmentId is Guid departmentId)
        {
            var department = await departments.GetByIdAsync(departmentId, ct);
            return department?.HeadId == actorId;
        }

        return false;
    }

    /// <summary>NT-04's list-level visibility: given a resolved directives.view scope, which of a
    /// set of directives the actor may see — Organisation sees all, Department sees only those
    /// routed to a department the actor heads, anything else sees none. Shared by
    /// ListDirectivesQuery and GetLeadershipReportQuery's own Directives section so the two never
    /// drift apart on who sees what.</summary>
    public static async Task<IReadOnlyList<Directive>> FilterVisibleAsync(
        IReadOnlyList<Directive> directives, Guid actorId, Scope scope, IDepartmentRepository departments, CancellationToken ct)
    {
        if (scope == Scope.Organisation)
            return directives;
        if (scope != Scope.Department)
            return [];

        var headedDepartmentIds = (await departments.ListAllAsync(ct))
            .Where(d => d.HeadId == actorId)
            .Select(d => d.Id)
            .ToHashSet();

        return directives.Where(d => d.AssignedToDepartmentId.HasValue && headedDepartmentIds.Contains(d.AssignedToDepartmentId.Value)).ToList();
    }
}
