using Pulse.Domain.Directives;

namespace Pulse.Application.Directives;

public record DirectiveDto(
    Guid Id,
    string Title,
    string? Description,
    string? SuccessCriteria,
    Guid AssignedByEngineerId,
    string AssignedByName,
    Guid? AssignedToEngineerId,
    string? AssignedToName,
    Guid? AssignedToDepartmentId,
    string? AssignedToDepartmentName,
    Guid? DepartmentAssignmentBatchId,
    DateOnly DueDate,
    bool IsOverdue,
    string Priority,
    string Status,
    string? ClarificationNote,
    DateTime? DoneAt,
    DateTime CreatedAt)
{
    public static DirectiveDto From(Directive d, string assignedByName, string? assignedToName, string? assignedToDepartmentName) =>
        new(
            d.Id, d.Title, d.Description, d.SuccessCriteria,
            d.AssignedByEngineerId, assignedByName,
            d.AssignedToEngineerId, assignedToName,
            d.AssignedToDepartmentId, assignedToDepartmentName,
            d.DepartmentAssignmentBatchId,
            d.DueDate,
            d.DueDate < DateOnly.FromDateTime(DateTime.UtcNow) && d.Status is not (DirectiveStatus.Done or DirectiveStatus.Cancelled),
            d.Priority.ToString(), d.Status.ToString(), d.ClarificationNote, d.DoneAt, d.CreatedAt);
}

public record DirectiveHistoryDto(Guid Id, string Field, string? OldValue, string? NewValue, Guid ActorId, string? ActorName, DateTime ChangedAt)
{
    public static DirectiveHistoryDto From(DirectiveHistory h, string? actorName) =>
        new(h.Id, h.Field, h.OldValue, h.NewValue, h.ActorId, actorName, h.ChangedAt);
}

/// <summary>BD-07: "the head sees the status of every task linked to their directives... with
/// assignee, status and due date."</summary>
public record LinkedTaskSummaryDto(Guid TaskId, string Title, Guid? AssigneeId, string? AssigneeName, string Status, DateOnly? DueDate);

/// <summary>BD-06: "progress is the share of linked tasks that are done, shown with a count of
/// overdue linked tasks" (section 5.4). Always computed live from the linked tasks' current
/// statuses at read time, never cached — trivially satisfies "updates within a minute of a linked
/// task changing status".</summary>
public record DirectiveProgressDto(int LinkedTaskCount, int DoneTaskCount, int OverdueTaskCount, int ProgressPercent)
{
    public static DirectiveProgressDto From(IReadOnlyList<LinkedTaskSummaryDto> linkedTasks)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var done = linkedTasks.Count(t => t.Status == "done");
        var overdue = linkedTasks.Count(t => t.Status != "done" && t.DueDate is DateOnly due && due < today);
        var percent = linkedTasks.Count == 0 ? 0 : (int)Math.Round(100.0 * done / linkedTasks.Count);
        return new(linkedTasks.Count, done, overdue, percent);
    }
}

/// <summary>Which of the directive's own workflow actions this specific caller may currently take
/// — same server-supplied-canX-booleans convention as TaskDto.CanRejectQa/CanApprovePrApproval, so
/// the frontend disables/hides buttons without re-deriving DirectivePolicy's assigner/assignee-side
/// and status-transition rules itself. Populated only by GetDirectiveQuery (the detail view) —
/// ListDirectivesQuery's plain DirectiveDtos carry no actor-specific action state, same split as
/// TaskDto's own detail-only fields.</summary>
// CanManageLinkedTasks (BD-01/02): whether this caller may link or unlink tasks — the directive's
// assignee side, while it's still open. The real gate is still LinkTaskToDirectiveCommand's own
// DirectivePolicy + tasks.edit check at the specific task; this is a UI convenience only.
public record DirectiveActionsDto(
    bool CanAccept, bool CanRequestClarification, bool CanAnswerClarification,
    bool CanMarkInProgress, bool CanMarkDone, bool CanReopen,
    bool CanEdit, bool CanReassign, bool CanCancel,
    bool CanManageLinkedTasks);

/// <summary>DR-03's "history: every change, with who made it and when" — the single-directive
/// detail view only; ListDirectivesQuery returns plain DirectiveDtos.</summary>
public record DirectiveDetailDto(
    DirectiveDto Directive, IReadOnlyList<DirectiveHistoryDto> History,
    DirectiveProgressDto Progress, IReadOnlyList<LinkedTaskSummaryDto> LinkedTasks,
    DirectiveActionsDto Actions);
