using Pulse.Domain.Common;
using Pulse.Domain.Directives;
using FluentAssertions;

namespace Pulse.UnitTests.Directives;

public class DirectiveTests
{
    private static readonly DateOnly DueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);

    private static Directive NewPeerDirective() =>
        Directive.Create("Ship v2", "Context", "Done when v2 ships", Guid.NewGuid(), Guid.NewGuid(), DueDate, DirectivePriority.High);

    private static Directive NewDepartmentDirective() =>
        Directive.CreateForDepartment("Ship v2", null, null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DueDate, DirectivePriority.Medium);

    [Fact]
    public void Create_rejects_a_blank_title()
    {
        var act = () => Directive.Create("   ", null, null, Guid.NewGuid(), Guid.NewGuid(), DueDate, DirectivePriority.Low);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Create_starts_in_Assigned_status()
    {
        var directive = NewPeerDirective();
        directive.Status.Should().Be(DirectiveStatus.Assigned);
        directive.AssignedToEngineerId.Should().NotBeNull();
        directive.AssignedToDepartmentId.Should().BeNull();
    }

    [Fact]
    public void CreateForDepartment_sets_the_department_target_and_batch_id()
    {
        var directive = NewDepartmentDirective();
        directive.AssignedToDepartmentId.Should().NotBeNull();
        directive.AssignedToEngineerId.Should().BeNull();
        directive.DepartmentAssignmentBatchId.Should().NotBeNull();
    }

    [Fact]
    public void Accept_moves_Assigned_to_Accepted()
    {
        var directive = NewPeerDirective();
        var actorId = Guid.NewGuid();

        directive.Accept(actorId);

        directive.Status.Should().Be(DirectiveStatus.Accepted);
        directive.History.Should().ContainSingle(h => h.Field == "status" && h.NewValue == "Accepted" && h.ActorId == actorId);
    }

    [Fact]
    public void Accept_rejects_a_directive_that_is_not_Assigned()
    {
        var directive = NewPeerDirective();
        directive.Accept(Guid.NewGuid());

        var act = () => directive.Accept(Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void RequestClarification_requires_a_note_and_moves_to_NeedsClarification()
    {
        var directive = NewPeerDirective();

        var act = () => directive.RequestClarification("   ", Guid.NewGuid());
        act.Should().Throw<DomainException>();

        directive.RequestClarification("What's the scope?", Guid.NewGuid());
        directive.Status.Should().Be(DirectiveStatus.NeedsClarification);
        directive.ClarificationNote.Should().Be("What's the scope?");
    }

    [Fact]
    public void RequestClarification_rejects_a_directive_already_accepted()
    {
        var directive = NewPeerDirective();
        directive.Accept(Guid.NewGuid());

        var act = () => directive.RequestClarification("Question", Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void AnswerClarification_returns_to_Assigned_and_clears_the_note()
    {
        var directive = NewPeerDirective();
        directive.RequestClarification("What's the scope?", Guid.NewGuid());

        directive.AnswerClarification("Everything in v2 milestone.", Guid.NewGuid());

        directive.Status.Should().Be(DirectiveStatus.Assigned);
        directive.ClarificationNote.Should().BeNull();
        directive.History.Should().Contain(h => h.Field == "clarification_answer" && h.NewValue == "Everything in v2 milestone.");
    }

    [Fact]
    public void AnswerClarification_rejects_a_directive_with_nothing_pending()
    {
        var directive = NewPeerDirective();
        var act = () => directive.AnswerClarification("Answer", Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void MarkInProgress_requires_Accepted_status()
    {
        var directive = NewPeerDirective();
        var act = () => directive.MarkInProgress(Guid.NewGuid());
        act.Should().Throw<DomainException>();

        directive.Accept(Guid.NewGuid());
        directive.MarkInProgress(Guid.NewGuid());
        directive.Status.Should().Be(DirectiveStatus.InProgress);
    }

    [Theory]
    [InlineData(DirectiveStatus.Accepted)]
    [InlineData(DirectiveStatus.InProgress)]
    public void MarkDone_succeeds_from_Accepted_or_InProgress_and_sets_DoneAt(DirectiveStatus from)
    {
        var directive = NewPeerDirective();
        directive.Accept(Guid.NewGuid());
        if (from == DirectiveStatus.InProgress)
            directive.MarkInProgress(Guid.NewGuid());

        directive.MarkDone(Guid.NewGuid());

        directive.Status.Should().Be(DirectiveStatus.Done);
        directive.DoneAt.Should().NotBeNull();
    }

    [Fact]
    public void MarkDone_rejects_a_directive_still_Assigned()
    {
        var directive = NewPeerDirective();
        var act = () => directive.MarkDone(Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Reopen_within_7_days_returns_to_InProgress_and_clears_DoneAt()
    {
        var directive = NewPeerDirective();
        directive.Accept(Guid.NewGuid());
        directive.MarkDone(Guid.NewGuid());

        directive.Reopen(Guid.NewGuid());

        directive.Status.Should().Be(DirectiveStatus.InProgress);
        directive.DoneAt.Should().BeNull();
    }

    [Fact]
    public void Reopen_rejects_a_directive_that_is_not_Done()
    {
        var directive = NewPeerDirective();
        var act = () => directive.Reopen(Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Cancel_is_allowed_from_every_non_terminal_status()
    {
        var directive = NewPeerDirective();
        directive.Cancel(Guid.NewGuid());
        directive.Status.Should().Be(DirectiveStatus.Cancelled);
    }

    [Theory]
    [InlineData(DirectiveStatus.Done)]
    [InlineData(DirectiveStatus.Cancelled)]
    public void Cancel_rejects_an_already_terminal_directive(DirectiveStatus terminal)
    {
        var directive = NewPeerDirective();
        if (terminal == DirectiveStatus.Done)
        {
            directive.Accept(Guid.NewGuid());
            directive.MarkDone(Guid.NewGuid());
        }
        else
        {
            directive.Cancel(Guid.NewGuid());
        }

        var act = () => directive.Cancel(Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void UpdateDetails_rejects_editing_a_done_or_cancelled_directive()
    {
        var directive = NewPeerDirective();
        directive.Cancel(Guid.NewGuid());

        var act = () => directive.UpdateDetails("New title", null, null, DueDate, DirectivePriority.Low, Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void UpdateDetails_records_history_only_for_changed_fields()
    {
        var directive = NewPeerDirective();

        directive.UpdateDetails("New title", "New description", null, DueDate.AddDays(1), DirectivePriority.Low, Guid.NewGuid());

        directive.Title.Should().Be("New title");
        directive.History.Should().Contain(h => h.Field == "title");
        directive.History.Should().Contain(h => h.Field == "due_date");
        directive.History.Should().Contain(h => h.Field == "priority");
    }

    [Fact]
    public void ReassignToEngineer_clears_the_department_target_and_resets_to_Assigned()
    {
        var directive = NewDepartmentDirective();
        directive.Accept(Guid.NewGuid());
        var newPeerId = Guid.NewGuid();

        directive.ReassignToEngineer(newPeerId, Guid.NewGuid());

        directive.AssignedToEngineerId.Should().Be(newPeerId);
        directive.AssignedToDepartmentId.Should().BeNull();
        directive.DepartmentAssignmentBatchId.Should().BeNull();
        directive.Status.Should().Be(DirectiveStatus.Assigned);
    }

    [Fact]
    public void ReassignToDepartment_clears_a_pending_clarification_note()
    {
        var directive = NewPeerDirective();
        directive.RequestClarification("Question", Guid.NewGuid());
        var newDepartmentId = Guid.NewGuid();

        directive.ReassignToDepartment(newDepartmentId, Guid.NewGuid());

        directive.AssignedToDepartmentId.Should().Be(newDepartmentId);
        directive.AssignedToEngineerId.Should().BeNull();
        directive.Status.Should().Be(DirectiveStatus.Assigned);
        directive.ClarificationNote.Should().BeNull();
    }

    [Fact]
    public void Reassign_rejects_a_done_or_cancelled_directive()
    {
        var directive = NewPeerDirective();
        directive.Cancel(Guid.NewGuid());

        var act = () => directive.ReassignToEngineer(Guid.NewGuid(), Guid.NewGuid());
        act.Should().Throw<DomainException>();
    }

    // ── Reminder markers (NT-02/NT-03) ─────────────────────────────────────

    [Fact]
    public void Reminder_markers_default_to_null_and_are_settable()
    {
        var directive = NewPeerDirective();
        directive.ThreeDayReminderSentAt.Should().BeNull();
        directive.DueDateReminderSentAt.Should().BeNull();
        directive.OverdueNotifiedAt.Should().BeNull();

        var now = DateTime.UtcNow;
        directive.MarkThreeDayReminderSent(now);
        directive.MarkDueDateReminderSent(now);
        directive.MarkOverdueNotified(now);

        directive.ThreeDayReminderSentAt.Should().Be(now);
        directive.DueDateReminderSentAt.Should().Be(now);
        directive.OverdueNotifiedAt.Should().Be(now);
    }

    [Fact]
    public void UpdateDetails_clears_reminder_markers_when_the_due_date_changes()
    {
        var directive = NewPeerDirective();
        var now = DateTime.UtcNow;
        directive.MarkThreeDayReminderSent(now);
        directive.MarkDueDateReminderSent(now);
        directive.MarkOverdueNotified(now);

        directive.UpdateDetails(directive.Title, null, null, DueDate.AddDays(10), DirectivePriority.Low, Guid.NewGuid());

        directive.ThreeDayReminderSentAt.Should().BeNull();
        directive.DueDateReminderSentAt.Should().BeNull();
        directive.OverdueNotifiedAt.Should().BeNull();
    }

    [Fact]
    public void UpdateDetails_keeps_reminder_markers_when_the_due_date_is_unchanged()
    {
        var directive = NewPeerDirective();
        var now = DateTime.UtcNow;
        directive.MarkDueDateReminderSent(now);

        directive.UpdateDetails("New title", null, null, DueDate, DirectivePriority.Low, Guid.NewGuid());

        directive.DueDateReminderSentAt.Should().Be(now);
    }

    [Fact]
    public void Reopen_clears_the_overdue_marker()
    {
        var directive = NewPeerDirective();
        directive.Accept(Guid.NewGuid());
        directive.MarkDone(Guid.NewGuid());
        directive.MarkOverdueNotified(DateTime.UtcNow); // hypothetically set before it was done

        directive.Reopen(Guid.NewGuid());

        directive.OverdueNotifiedAt.Should().BeNull();
    }
}
