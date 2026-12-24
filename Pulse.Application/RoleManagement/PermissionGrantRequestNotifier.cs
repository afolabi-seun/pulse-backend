using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Notifications;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;

namespace Pulse.Application.RoleManagement;

/// <summary>Who hears about a permission grant request: the other approvers when it is raised, and the
/// requester when it is decided or lapses.</summary>
public class PermissionGrantRequestNotifier
{
    private readonly IEngineerRepository _engineers;
    private readonly IRoleRepository _roles;
    private readonly INotificationDispatcher _notify;
    private readonly IAppSettings _settings;

    public PermissionGrantRequestNotifier(
        IEngineerRepository engineers, IRoleRepository roles, INotificationDispatcher notify, IAppSettings settings)
    {
        _engineers = engineers;
        _roles = roles;
        _notify = notify;
        _settings = settings;
    }

    public async Task RequestedAsync(PermissionGrantRequest request, string roleName, CancellationToken ct)
    {
        var approvers = (await _roles.ListPermissionHoldersAsync("roles.manage", Scope.Organisation, ct))
            .Where(h => h.Id != request.RequestedById)
            .ToList();
        if (approvers.Count == 0) return;

        var requesterName = (await _engineers.GetByIdAsync(request.RequestedById, ct))?.Name ?? "Someone";
        foreach (var approver in approvers)
            await SendAsync(approver.Id, approver.Email, approver.Name, NotificationKind.PermissionGrantRequested, request, roleName,
                requesterName, null, $"Permission needs approval: {request.PermissionKey}",
                $"<strong>{WebUtility.HtmlEncode(requesterName)}</strong> wants to give the <strong>{WebUtility.HtmlEncode(roleName)}</strong> role <strong>{request.PermissionKey}</strong> ({request.Scope}). It is a sensitive permission, so it needs a second person's approval before it takes effect.",
                "/admin/approvals", ct);
    }

    public Task ApprovedAsync(PermissionGrantRequest request, string roleName, CancellationToken ct) =>
        ToRequesterAsync(request, roleName, NotificationKind.PermissionGrantApproved, "approved", "was approved and is in effect now.", ct);

    public Task RejectedAsync(PermissionGrantRequest request, string roleName, CancellationToken ct) =>
        ToRequesterAsync(request, roleName, NotificationKind.PermissionGrantRejected, "rejected",
            "was rejected. Nothing changed."
            + (string.IsNullOrWhiteSpace(request.RejectionReason) ? "" : $" Reason: {WebUtility.HtmlEncode(request.RejectionReason)}"), ct);

    public Task ExpiredAsync(PermissionGrantRequest request, string roleName, CancellationToken ct) =>
        ToRequesterAsync(request, roleName, NotificationKind.PermissionGrantExpired, "expired", "was not decided within 7 days, so it expired. Nothing changed.", ct);

    private async Task ToRequesterAsync(
        PermissionGrantRequest request, string roleName, string kind, string verb, string outcome, CancellationToken ct)
    {
        var requester = await _engineers.GetByIdAsync(request.RequestedById, ct);
        if (requester is null) return;

        var decider = request.DecidedById is { } id ? (await _engineers.GetByIdAsync(id, ct))?.Name : null;
        await SendAsync(requester.Id, requester.Email, requester.Name, kind, request, roleName, requester.Name, decider,
            $"Permission request {verb}: {request.PermissionKey}",
            $"Your request to give the <strong>{WebUtility.HtmlEncode(roleName)}</strong> role <strong>{request.PermissionKey}</strong> ({request.Scope}) {outcome}",
            "/admin/roles", ct);
    }

    private async Task SendAsync(
        Guid recipientId, string email, string name, string kind, PermissionGrantRequest request, string roleName,
        string requesterName, string? deciderName, string subject, string sentence, string path, CancellationToken ct)
    {
        var body = $"""
            <p>Hi {WebUtility.HtmlEncode(name)},</p>
            <p>{sentence}</p>
            {EmailTemplate.Button($"{_settings.AppBaseUrl}{path}", "Open Pulse")}
            """;

        await _notify.NotifyAsync(recipientId, kind,
            new
            {
                requestId = request.Id, roleId = request.RoleId, roleName,
                permissionKey = request.PermissionKey, scope = request.Scope.ToString(),
                requestedByName = requesterName, decidedByName = deciderName, reason = request.RejectionReason,
            },
            new NotificationEmail(email, subject, EmailTemplate.Layout(body)), ct);
    }
}
