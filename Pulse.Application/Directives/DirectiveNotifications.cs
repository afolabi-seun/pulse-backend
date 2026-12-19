using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Directives;
using Pulse.Domain.Engineers;
using Pulse.Domain.Notifications;

namespace Pulse.Application.Directives;

/// <summary>Who hears about a directive. Every send goes through <see cref="INotificationDispatcher"/>, so
/// each person's email and chat preferences apply (NT-02's opt-out) and the inbox always records it.</summary>
public static class DirectiveNotifications
{
    public static async Task NotifyAssignedAsync(
        Directive directive, Engineer assignee, Guid actorId,
        IEngineerRepository engineers, INotificationDispatcher dispatcher, IAppSettings settings, CancellationToken ct)
    {
        var assigner = await engineers.GetByIdAsync(actorId, ct);
        await SendAsync(assignee, NotificationKind.DirectiveAssigned,
            new { directiveId = directive.Id, title = directive.Title, assignedByName = assigner?.Name },
            "New directive", $"""
                <p>Hi {WebUtility.HtmlEncode(assignee.Name)},</p>
                <p><strong>{WebUtility.HtmlEncode(assigner?.Name ?? "Leadership")}</strong> assigned you a directive:
                <strong>{WebUtility.HtmlEncode(directive.Title)}</strong>, due {directive.DueDate:d MMMM yyyy}.</p>
                {EmailTemplate.Button($"{settings.AppBaseUrl}/directives/{directive.Id}", "View directive")}
                """,
            dispatcher, ct);
    }

    public static async Task NotifyAssignerAsync(
        Directive directive, string kind, string subject, Func<Engineer, string> body,
        IEngineerRepository engineers, INotificationDispatcher dispatcher, CancellationToken ct)
    {
        var assigner = await engineers.GetByIdAsync(directive.AssignedByEngineerId, ct);
        if (assigner is null)
            return;

        await SendAsync(assigner, kind, new { directiveId = directive.Id, title = directive.Title }, subject, body(assigner), dispatcher, ct);
    }

    public static async Task NotifyAssigneeSideAsync(
        Directive directive, string kind, string subject, Func<Engineer, string> body,
        IEngineerRepository engineers, IDepartmentRepository departments, INotificationDispatcher dispatcher, CancellationToken ct)
    {
        Engineer? recipient = directive.AssignedToEngineerId is Guid peerId
            ? await engineers.GetByIdAsync(peerId, ct)
            : directive.AssignedToDepartmentId is Guid deptId
                ? await ResolveDepartmentHeadAsync(deptId, departments, engineers, ct)
                : null;

        if (recipient is null)
            return;

        await SendAsync(recipient, kind, new { directiveId = directive.Id, title = directive.Title }, subject, body(recipient), dispatcher, ct);
    }

    private static async Task<Engineer?> ResolveDepartmentHeadAsync(
        Guid departmentId, IDepartmentRepository departments, IEngineerRepository engineers, CancellationToken ct)
    {
        var department = await departments.GetByIdAsync(departmentId, ct);
        return department?.HeadId is Guid headId ? await engineers.GetByIdAsync(headId, ct) : null;
    }

    private static Task SendAsync(
        Engineer recipient, string kind, object payload, string subject, string bodyHtml,
        INotificationDispatcher dispatcher, CancellationToken ct) =>
        dispatcher.NotifyAsync(recipient.Id, kind, payload,
            new NotificationEmail(recipient.Email, subject, EmailTemplate.Layout(bodyHtml)), ct);
}
