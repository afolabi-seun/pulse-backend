using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Directives;

namespace Pulse.Application.Directives;

/// <summary>Batch-joins the engineer/department names a <see cref="DirectiveDto"/> needs — same
/// "denormalize at query time" shape as ListTimeEntriesQuery.ToDtosAsync, shared across every
/// command/query that returns one or more directives so each doesn't repeat the join.</summary>
public static class DirectiveNaming
{
    public static async Task<DirectiveDto> ToDtoAsync(
        Directive directive, IEngineerRepository engineers, IDepartmentRepository departments, CancellationToken ct) =>
        (await ToDtosAsync([directive], engineers, departments, ct))[0];

    public static async Task<IReadOnlyList<DirectiveDto>> ToDtosAsync(
        IReadOnlyList<Directive> directives, IEngineerRepository engineers, IDepartmentRepository departments, CancellationToken ct)
    {
        var engineerIds = directives
            .SelectMany(d => new[] { (Guid?)d.AssignedByEngineerId, d.AssignedToEngineerId })
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
        var namesById = (await engineers.GetByIdsAsync(engineerIds, ct)).ToDictionary(e => e.Id, e => e.Name);

        var deptNamesById = (await departments.ListAllAsync(ct)).ToDictionary(d => d.Id, d => d.Name);

        return directives.Select(d => DirectiveDto.From(
            d,
            namesById.GetValueOrDefault(d.AssignedByEngineerId, "Unknown"),
            d.AssignedToEngineerId is Guid peerId ? namesById.GetValueOrDefault(peerId, "Unknown") : null,
            d.AssignedToDepartmentId is Guid deptId ? deptNamesById.GetValueOrDefault(deptId, "Unknown") : null)
        ).ToList();
    }

    public static async Task<IReadOnlyList<LinkedTaskSummaryDto>> ToLinkedTaskDtosAsync(
        Guid directiveId, ITaskRepository tasks, IEngineerRepository engineers, CancellationToken ct)
    {
        var linked = await tasks.GetByDirectiveIdAsync(directiveId, ct);
        var assigneeIds = linked.Where(t => t.AssigneeId.HasValue).Select(t => t.AssigneeId!.Value).Distinct().ToList();
        var namesById = assigneeIds.Count > 0
            ? (await engineers.GetByIdsAsync(assigneeIds, ct)).ToDictionary(e => e.Id, e => e.Name)
            : new Dictionary<Guid, string>();

        return linked.Select(t => new LinkedTaskSummaryDto(
            t.Id, t.Title, t.AssigneeId,
            t.AssigneeId.HasValue ? namesById.GetValueOrDefault(t.AssigneeId.Value) : null,
            Camel(t.Status.ToString()), t.DueDate)
        ).ToList();
    }

    private static string Camel(string s) => s.Length == 0 ? s : char.ToLower(s[0]) + s[1..];

    public static async Task<IReadOnlyList<DirectiveHistoryDto>> ToHistoryDtosAsync(
        IReadOnlyList<DirectiveHistory> history, IEngineerRepository engineers, CancellationToken ct)
    {
        var actorIds = history.Select(h => h.ActorId).Distinct().ToList();
        var namesById = (await engineers.GetByIdsAsync(actorIds, ct)).ToDictionary(e => e.Id, e => e.Name);

        return history
            .OrderByDescending(h => h.ChangedAt)
            .Select(h => DirectiveHistoryDto.From(h, namesById.GetValueOrDefault(h.ActorId)))
            .ToList();
    }
}
