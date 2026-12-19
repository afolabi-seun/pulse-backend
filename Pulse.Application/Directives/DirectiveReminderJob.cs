using System.Net;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Directives;
using Pulse.Domain.Engineers;
using Pulse.Domain.Notifications;

namespace Pulse.Application.Directives;

/// <summary>NT-02/NT-03: due-date reminders (3 days before and on the due date, to the assigner and the
/// assignee side) and the assigner's one-time "is overdue" notice. Each is sent once per directive, gated
/// by the matching timestamp on the directive, which a new due date clears. Runs per organization.</summary>
public class DirectiveReminderJob : IRecurringJob
{
    private readonly IDirectiveRepository _directives;
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;
    private readonly INotificationDispatcher _notify;
    private readonly TimeProvider _clock;

    public DirectiveReminderJob(
        IDirectiveRepository directives, IDepartmentRepository departments, IEngineerRepository engineers,
        INotificationDispatcher notify, TimeProvider? clock = null)
    {
        _directives = directives;
        _departments = departments;
        _engineers = engineers;
        _notify = notify;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var anyChanged = false;

        foreach (var directive in await _directives.ListActiveAsync(ct))
        {
            var daysUntilDue = directive.DueDate.DayNumber - today.DayNumber;

            if (daysUntilDue == 3 && directive.ThreeDayReminderSentAt is null)
            {
                await SendDueDateReminderAsync(directive, "in 3 days", ct);
                directive.MarkThreeDayReminderSent(now);
                anyChanged = true;
            }
            else if (daysUntilDue == 0 && directive.DueDateReminderSentAt is null)
            {
                await SendDueDateReminderAsync(directive, "today", ct);
                directive.MarkDueDateReminderSent(now);
                anyChanged = true;
            }
            else if (daysUntilDue < 0 && directive.OverdueNotifiedAt is null)
            {
                await DirectiveNotifications.NotifyAssignerAsync(
                    directive, NotificationKind.DirectiveOverdue, $"Overdue: {directive.Title}",
                    assigner => $"""
                        <p>Hi {WebUtility.HtmlEncode(assigner.Name)},</p>
                        <p>Your directive <strong>{WebUtility.HtmlEncode(directive.Title)}</strong> was due {directive.DueDate:d MMMM yyyy} and is now overdue.</p>
                        """,
                    _engineers, _notify, ct);
                directive.MarkOverdueNotified(now);
                anyChanged = true;
            }
        }

        if (anyChanged)
            await _directives.SaveChangesAsync(ct);
    }

    private async Task SendDueDateReminderAsync(Directive directive, string when, CancellationToken ct)
    {
        string Body(Engineer recipient) => $"""
            <p>Hi {WebUtility.HtmlEncode(recipient.Name)},</p>
            <p>The directive <strong>{WebUtility.HtmlEncode(directive.Title)}</strong> is due {when} ({directive.DueDate:d MMMM yyyy}).</p>
            """;

        await DirectiveNotifications.NotifyAssignerAsync(
            directive, NotificationKind.DirectiveDueDateReminder, $"Directive due {when}: {directive.Title}", Body,
            _engineers, _notify, ct);
        await DirectiveNotifications.NotifyAssigneeSideAsync(
            directive, NotificationKind.DirectiveDueDateReminder, $"Directive due {when}: {directive.Title}", Body,
            _engineers, _departments, _notify, ct);
    }
}
