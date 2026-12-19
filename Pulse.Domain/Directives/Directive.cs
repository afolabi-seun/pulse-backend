using Pulse.Domain.Common;
using Pulse.Domain.Organizations;

namespace Pulse.Domain.Directives;

/// <summary>
/// Directives v2 spec section 5:
/// a piece of high-level work with an owner and a due date, that does not belong to a project.
/// Assigned either to a peer (another Leadership member or the Operating Executive — DR-01) or to a
/// department (routed to its head — DR-02), never both. Department-targeting a directive to several
/// departments at once creates one <see cref="Directive"/> row per department, sharing one
/// <see cref="DepartmentAssignmentBatchId"/> so the assigner's UI groups them together.
///
/// Breaking a directive down into linked Pulse tasks (BD-01..BD-08, Phase C) lives on
/// <see cref="Tasks.PulseTask.DirectiveId"/> — nothing here needs to know about it. The three
/// reminder-sent markers below exist solely so DirectiveReminderJob (NT-02/NT-03, Phase D) never
/// sends the same reminder twice; they are system bookkeeping, not part of the status workflow and
/// not written to <see cref="History"/> (no actor makes these changes).
/// </summary>
public class Directive : Entity
{
    /// <summary>Owning organization, stamped from the caller when the row is saved.</summary>
    public Guid OrganizationId { get; private set; } = Organization.DefaultId;
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? SuccessCriteria { get; private set; }
    public Guid AssignedByEngineerId { get; private set; }
    public Guid? AssignedToEngineerId { get; private set; }
    public Guid? AssignedToDepartmentId { get; private set; }
    /// <summary>Shared by every copy created from a single assign-to-departments action (DR-02).
    /// Null for a peer-assigned directive, which is never split into copies.</summary>
    public Guid? DepartmentAssignmentBatchId { get; private set; }
    public DateOnly DueDate { get; private set; }
    public DirectivePriority Priority { get; private set; }
    public DirectiveStatus Status { get; private set; } = DirectiveStatus.Assigned;
    /// <summary>The assignee's open question while <see cref="DirectiveStatus.NeedsClarification"/>.
    /// Cleared the moment it's answered — the answer text itself isn't persisted as its own field,
    /// same "not duplicated elsewhere once cleared" idiom as PulseTask.RejectPrApproval's PrLink;
    /// both the question and the answer live in <see cref="History"/> and the notification sent.</summary>
    public string? ClarificationNote { get; private set; }
    /// <summary>Set by <see cref="MarkDone"/>, cleared by <see cref="Reopen"/> — gates the 7-day
    /// reopen window (decision table 5.2's "the assigner can reopen it within 7 days").</summary>
    public DateTime? DoneAt { get; private set; }
    /// <summary>NT-03's "3 days before" reminder — set once sent, cleared whenever the due date
    /// changes so the threshold is re-evaluated against the new date.</summary>
    public DateTime? ThreeDayReminderSentAt { get; private set; }
    /// <summary>NT-03's "on the due date" reminder.</summary>
    public DateTime? DueDateReminderSentAt { get; private set; }
    /// <summary>NT-02's "is overdue" notification to the assigner — sent once, not re-sent every
    /// day it stays overdue.</summary>
    public DateTime? OverdueNotifiedAt { get; private set; }

    private static readonly TimeSpan ReopenWindow = TimeSpan.FromDays(7);

    private readonly List<DirectiveHistory> _history = [];
    public IReadOnlyList<DirectiveHistory> History => _history;

    private Directive() { }

    public static Directive Create(
        string title, string? description, string? successCriteria,
        Guid assignedByEngineerId, Guid assignedToEngineerId, DateOnly dueDate, DirectivePriority priority)
    {
        ValidateTitle(title);
        return new()
        {
            Title = title.Trim(),
            Description = description,
            SuccessCriteria = successCriteria,
            AssignedByEngineerId = assignedByEngineerId,
            AssignedToEngineerId = assignedToEngineerId,
            DueDate = dueDate,
            Priority = priority,
        };
    }

    public static Directive CreateForDepartment(
        string title, string? description, string? successCriteria,
        Guid assignedByEngineerId, Guid assignedToDepartmentId, Guid departmentAssignmentBatchId,
        DateOnly dueDate, DirectivePriority priority)
    {
        ValidateTitle(title);
        return new()
        {
            Title = title.Trim(),
            Description = description,
            SuccessCriteria = successCriteria,
            AssignedByEngineerId = assignedByEngineerId,
            AssignedToDepartmentId = assignedToDepartmentId,
            DepartmentAssignmentBatchId = departmentAssignmentBatchId,
            DueDate = dueDate,
            Priority = priority,
        };
    }

    /// <summary>DR-05: the assignee's alternative to Accept, offered at the same decision point —
    /// only while still awaiting a first response.</summary>
    public void Accept(Guid actorId)
    {
        if (Status != DirectiveStatus.Assigned)
            throw new DomainException($"Cannot accept a directive in {Status} status.");

        Status = DirectiveStatus.Accepted;
        _history.Add(DirectiveHistory.Record(Id, "status", DirectiveStatus.Assigned.ToString(), Status.ToString(), actorId));
    }

    public void RequestClarification(string note, Guid actorId)
    {
        if (Status != DirectiveStatus.Assigned)
            throw new DomainException("Clarification can only be requested while a directive is awaiting a first response.");
        if (string.IsNullOrWhiteSpace(note))
            throw new DomainException("A note is required to request clarification.");

        var old = Status.ToString();
        Status = DirectiveStatus.NeedsClarification;
        ClarificationNote = note.Trim();
        _history.Add(DirectiveHistory.Record(Id, "status", old, Status.ToString(), actorId));
        _history.Add(DirectiveHistory.Record(Id, "clarification_note", null, ClarificationNote, actorId));
    }

    public void AnswerClarification(string answer, Guid actorId)
    {
        if (Status != DirectiveStatus.NeedsClarification)
            throw new DomainException("No clarification request is pending for this directive.");
        if (string.IsNullOrWhiteSpace(answer))
            throw new DomainException("An answer is required.");

        var note = ClarificationNote;
        Status = DirectiveStatus.Assigned;
        ClarificationNote = null;
        _history.Add(DirectiveHistory.Record(Id, "status", DirectiveStatus.NeedsClarification.ToString(), Status.ToString(), actorId));
        _history.Add(DirectiveHistory.Record(Id, "clarification_answer", note, answer.Trim(), actorId));
    }

    /// <summary>The assignee's own manual path to In progress (decision table 5.2). The system's
    /// own path — "when the first linked task starts" — depends on task linking, a later phase.</summary>
    public void MarkInProgress(Guid actorId)
    {
        if (Status != DirectiveStatus.Accepted)
            throw new DomainException($"Cannot start work on a directive in {Status} status.");

        Status = DirectiveStatus.InProgress;
        _history.Add(DirectiveHistory.Record(Id, "status", DirectiveStatus.Accepted.ToString(), Status.ToString(), actorId));
    }

    public void MarkDone(Guid actorId)
    {
        if (Status is not (DirectiveStatus.Accepted or DirectiveStatus.InProgress))
            throw new DomainException($"Cannot mark a directive in {Status} status as done.");

        var old = Status.ToString();
        Status = DirectiveStatus.Done;
        DoneAt = DateTime.UtcNow;
        _history.Add(DirectiveHistory.Record(Id, "status", old, Status.ToString(), actorId));
    }

    public void Reopen(Guid actorId)
    {
        if (Status != DirectiveStatus.Done)
            throw new DomainException("Only a done directive can be reopened.");
        if (DoneAt is null || DateTime.UtcNow - DoneAt.Value > ReopenWindow)
            throw new DomainException("A directive can only be reopened within 7 days of being marked done.");

        Status = DirectiveStatus.InProgress;
        DoneAt = null;
        OverdueNotifiedAt = null;
        _history.Add(DirectiveHistory.Record(Id, "status", DirectiveStatus.Done.ToString(), Status.ToString(), actorId));
    }

    public void Cancel(Guid actorId)
    {
        if (Status is DirectiveStatus.Done or DirectiveStatus.Cancelled)
            throw new DomainException($"Cannot cancel a directive in {Status} status.");

        var old = Status.ToString();
        Status = DirectiveStatus.Cancelled;
        _history.Add(DirectiveHistory.Record(Id, "status", old, Status.ToString(), actorId));
    }

    public void UpdateDetails(string title, string? description, string? successCriteria, DateOnly dueDate, DirectivePriority priority, Guid actorId)
    {
        if (Status is DirectiveStatus.Done or DirectiveStatus.Cancelled)
            throw new DomainException($"Cannot edit a directive in {Status} status.");
        ValidateTitle(title);

        var trimmedTitle = title.Trim();
        if (Title != trimmedTitle)
            _history.Add(DirectiveHistory.Record(Id, "title", Title, trimmedTitle, actorId));
        if (DueDate != dueDate)
        {
            _history.Add(DirectiveHistory.Record(Id, "due_date", DueDate.ToString("O"), dueDate.ToString("O"), actorId));
            // The reminder thresholds are relative to the due date — re-evaluate them against the
            // new one rather than skip a reminder the old date already (or hadn't yet) earned.
            ThreeDayReminderSentAt = null;
            DueDateReminderSentAt = null;
            OverdueNotifiedAt = null;
        }
        if (Priority != priority)
            _history.Add(DirectiveHistory.Record(Id, "priority", Priority.ToString(), priority.ToString(), actorId));

        Title = trimmedTitle;
        Description = description;
        SuccessCriteria = successCriteria;
        DueDate = dueDate;
        Priority = priority;
    }

    /// <summary>Reassigning to a new peer restarts their acknowledgment cycle — a party who hasn't
    /// yet seen the directive has nothing to have accepted or questioned.</summary>
    public void ReassignToEngineer(Guid newAssigneeEngineerId, Guid actorId)
    {
        if (Status is DirectiveStatus.Done or DirectiveStatus.Cancelled)
            throw new DomainException($"Cannot reassign a directive in {Status} status.");

        var old = AssignedToEngineerId?.ToString() ?? AssignedToDepartmentId?.ToString();
        AssignedToEngineerId = newAssigneeEngineerId;
        AssignedToDepartmentId = null;
        DepartmentAssignmentBatchId = null;
        ResetToAssigned(actorId, old, newAssigneeEngineerId.ToString());
    }

    public void ReassignToDepartment(Guid newDepartmentId, Guid actorId)
    {
        if (Status is DirectiveStatus.Done or DirectiveStatus.Cancelled)
            throw new DomainException($"Cannot reassign a directive in {Status} status.");

        var old = AssignedToEngineerId?.ToString() ?? AssignedToDepartmentId?.ToString();
        AssignedToDepartmentId = newDepartmentId;
        AssignedToEngineerId = null;
        ResetToAssigned(actorId, old, newDepartmentId.ToString());
    }

    private void ResetToAssigned(Guid actorId, string? oldTarget, string newTarget)
    {
        _history.Add(DirectiveHistory.Record(Id, "assigned_to", oldTarget, newTarget, actorId));
        if (Status == DirectiveStatus.Assigned)
            return;

        var oldStatus = Status.ToString();
        Status = DirectiveStatus.Assigned;
        ClarificationNote = null;
        _history.Add(DirectiveHistory.Record(Id, "status", oldStatus, Status.ToString(), actorId));
    }

    private static void ValidateTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainException("Title is required.");
    }

    public void MarkThreeDayReminderSent(DateTime at) => ThreeDayReminderSentAt = at;
    public void MarkDueDateReminderSent(DateTime at) => DueDateReminderSentAt = at;
    public void MarkOverdueNotified(DateTime at) => OverdueNotifiedAt = at;
}
