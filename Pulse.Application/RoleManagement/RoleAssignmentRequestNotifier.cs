using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Notifications;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;

namespace Pulse.Application.RoleManagement;

/// <summary>Who hears about a role request: the other approvers when it is raised, and the requester
/// when it is decided or lapses.</summary>
public class RoleAssignmentRequestNotifier
{
    private readonly IEngineerRepository _engineers;
    private readonly IRoleRepository _roles;
    private readonly INotificationDispatcher _notify;
    private readonly IAppSettings _settings;

    public RoleAssignmentRequestNotifier(
        IEngineerRepository engineers, IRoleRepository roles, INotificationDispatcher notify, IAppSettings settings)
    {
        _engineers = engineers;
        _roles = roles;
        _notify = notify;
        _settings = settings;
    }

    public async Task RequestedAsync(RoleAssignmentRequest request, CancellationToken ct)
    {
        var approvers = (await _roles.ListPermissionHoldersAsync("roles.manage", Scope.Organisation, ct))
            .Where(h => h.Id != request.RequestedById && h.Id != request.TargetEngineerId)
            .ToList();

        var (targetName, requesterName) = await NamesAsync(request, ct);
        foreach (var approver in approvers)
            await SendAsync(approver.Id, approver.Email, approver.Name, NotificationKind.RoleAssignmentRequested, request,
                targetName, requesterName, $"Role needs approval: {Label(request)} for {targetName}",
                $"<strong>{WebUtility.HtmlEncode(requesterName)}</strong> wants to give <strong>{WebUtility.HtmlEncode(targetName)}</strong> the <strong>{Label(request)}</strong> role. It needs a second person's approval before it takes effect.",
                "/admin/approvals", ct);
    }

    public Task ApprovedAsync(RoleAssignmentRequest request, CancellationToken ct) =>
        ToRequesterAsync(request, NotificationKind.RoleAssignmentApproved, "approved", "was approved and is in effect now.", ct);

    public Task RejectedAsync(RoleAssignmentRequest request, CancellationToken ct) =>
        ToRequesterAsync(request, NotificationKind.RoleAssignmentRejected, "rejected",
            "was rejected. Nothing changed."
            + (string.IsNullOrWhiteSpace(request.RejectionReason) ? "" : $" Reason: {WebUtility.HtmlEncode(request.RejectionReason)}"), ct);

    public Task ExpiredAsync(RoleAssignmentRequest request, CancellationToken ct) =>
        ToRequesterAsync(request, NotificationKind.RoleAssignmentExpired, "expired", "was not decided within 7 days, so it expired. Nothing changed.", ct);

    private async Task ToRequesterAsync(RoleAssignmentRequest request, string kind, string verb, string outcome, CancellationToken ct)
    {
        var requester = await _engineers.GetByIdAsync(request.RequestedById, ct);
        if (requester is null) return;

        var (targetName, requesterName) = await NamesAsync(request, ct);
        await SendAsync(requester.Id, requester.Email, requester.Name, kind, request, targetName, requesterName,
            $"Role request {verb}: {Label(request)} for {targetName}",
            $"Your request to give <strong>{WebUtility.HtmlEncode(targetName)}</strong> the <strong>{Label(request)}</strong> role {outcome}",
            "/admin/users", ct);
    }

    private async Task<(string Target, string Requester)> NamesAsync(RoleAssignmentRequest request, CancellationToken ct) =>
        ((await _engineers.GetByIdAsync(request.TargetEngineerId, ct))?.Name ?? "someone",
         (await _engineers.GetByIdAsync(request.RequestedById, ct))?.Name ?? "Someone");

    private static string Label(RoleAssignmentRequest request) => request.RoleName.Replace('_', ' ');

    private async Task SendAsync(
        Guid recipientId, string email, string name, string kind, RoleAssignmentRequest request,
        string targetName, string requesterName, string subject, string sentence, string path, CancellationToken ct)
    {
        var body = $"""
            <p>Hi {WebUtility.HtmlEncode(name)},</p>
            <p>{sentence}</p>
            {EmailTemplate.Button($"{_settings.AppBaseUrl}{path}", "Open Pulse")}
            """;

        await _notify.NotifyAsync(recipientId, kind,
            new
            {
                requestId = request.Id, roleName = Label(request), targetName, requestedByName = requesterName,
                reason = request.RejectionReason,
            },
            new NotificationEmail(email, subject, EmailTemplate.Layout(body)), ct);
    }
}
