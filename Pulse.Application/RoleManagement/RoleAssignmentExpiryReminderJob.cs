using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Engineers;
using Pulse.Domain.Notifications;

namespace Pulse.Application.RoleManagement;

/// <summary>RB-05 (Cadence's RoleAssignmentExpiryReminderJob): "access ends automatically at the
/// date; the person and the assigner are notified 3 days before." Auto-expiry is already free -
/// every IRoleAccessResolver query already filters on RoleAssignment.EndDate - so this job is only
/// the 3-day warning, sent at most once per assignment (ExpiryReminderSentAt, the same
/// single-timestamp idempotency shape PausedTaskReminderJob's own reminder field uses). Runs once
/// per organization via OrganizationJobRunner, same as every other IRecurringJob here.</summary>
public class RoleAssignmentExpiryReminderJob : IRecurringJob
{
    private readonly IRoleAssignmentSync _roleAssignments;
    private readonly IEngineerRepository _engineers;
    private readonly INotificationDispatcher _notify;
    private readonly TimeProvider _clock;

    public RoleAssignmentExpiryReminderJob(
        IRoleAssignmentSync roleAssignments, IEngineerRepository engineers, INotificationDispatcher notify, TimeProvider? clock = null)
    {
        _roleAssignments = roleAssignments;
        _engineers = engineers;
        _notify = notify;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var dueDate = today.AddDays(3);

        var expiring = await _roleAssignments.ListExpiringOnAsync(dueDate, ct);
        if (expiring.Count == 0)
            return;

        foreach (var assignment in expiring)
        {
            var holder = await _engineers.GetByIdAsync(assignment.EngineerId, ct);
            if (holder is not null)
                await SendAsync(holder, assignment, isAssigner: false, ct);

            if (assignment.AssignedById is Guid assignerId && assignerId != assignment.EngineerId)
            {
                var assigner = await _engineers.GetByIdAsync(assignerId, ct);
                if (assigner is not null)
                    await SendAsync(assigner, assignment, isAssigner: true, ct);
            }

            await _roleAssignments.MarkExpiryReminderSentAsync(assignment.Id, now, ct);
        }
    }

    private async Task SendAsync(Engineer recipient, RoleAssignmentDetail assignment, bool isAssigner, CancellationToken ct)
    {
        var roleLabel = assignment.RoleDescription ?? assignment.RoleName;
        var body = isAssigner
            ? $"""
                <p>Hi {WebUtility.HtmlEncode(recipient.Name)},</p>
                <p>The <strong>{WebUtility.HtmlEncode(roleLabel)}</strong> role you assigned ends on {assignment.EndDate:d MMMM yyyy}.</p>
                """
            : $"""
                <p>Hi {WebUtility.HtmlEncode(recipient.Name)},</p>
                <p>Your <strong>{WebUtility.HtmlEncode(roleLabel)}</strong> role ends on {assignment.EndDate:d MMMM yyyy}.</p>
                """;

        await _notify.NotifyAsync(recipient.Id, NotificationKind.RoleAssignmentExpiringSoon,
            new { role = assignment.RoleName, endDate = assignment.EndDate?.ToString("yyyy-MM-dd") },
            new NotificationEmail(recipient.Email, $"Role ending soon: {roleLabel}", EmailTemplate.Layout(body)), ct);
    }
}
