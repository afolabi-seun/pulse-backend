using System.Net;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Directives;
using Pulse.Domain.Notifications;

namespace Pulse.Application.Directives;

/// <summary>BD-08: the assignee side is prompted once every linked task is done. Called after a task
/// carrying a DirectiveId reaches Done: marked done, bulk-marked done, or accepted by QA. It only
/// notifies; a directive never closes on its own.</summary>
public static class DirectiveProgressNotifier
{
    public static async Task NotifyIfAllLinkedTasksDoneAsync(
        Guid? directiveId, ITaskRepository tasks, IDirectiveRepository directives, IDepartmentRepository departments,
        IEngineerRepository engineers, INotificationDispatcher dispatcher, CancellationToken ct)
    {
        if (directiveId is not Guid id)
            return;

        var directive = await directives.GetByIdAsync(id, ct);
        if (directive is null || directive.Status is DirectiveStatus.Done or DirectiveStatus.Cancelled)
            return;

        var linked = await tasks.GetByDirectiveIdAsync(id, ct);
        if (linked.Count == 0 || linked.Any(t => t.Status != Domain.Tasks.TaskStatus.Done))
            return;

        await DirectiveNotifications.NotifyAssigneeSideAsync(
            directive, NotificationKind.DirectiveAllLinkedTasksDone, $"All tasks done: {directive.Title}",
            recipient => $"""
                <p>Hi {WebUtility.HtmlEncode(recipient.Name)},</p>
                <p>Every task linked to <strong>{WebUtility.HtmlEncode(directive.Title)}</strong> is now done. Consider marking the directive done.</p>
                """,
            engineers, departments, dispatcher, ct);
    }
}
