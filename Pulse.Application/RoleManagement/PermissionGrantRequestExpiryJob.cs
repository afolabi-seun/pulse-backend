using Pulse.Application.Common.Interfaces;

namespace Pulse.Application.RoleManagement;

/// <summary>A permission grant request left undecided for 7 calendar days expires, and the requester is told.</summary>
public class PermissionGrantRequestExpiryJob : IRecurringJob
{
    private readonly IPermissionGrantRequestRepository _requests;
    private readonly IRoleRepository _roles;
    private readonly PermissionGrantRequestNotifier _notifier;
    private readonly TimeProvider _clock;

    public PermissionGrantRequestExpiryJob(
        IPermissionGrantRequestRepository requests, IRoleRepository roles, PermissionGrantRequestNotifier notifier,
        TimeProvider? clock = null)
    {
        _requests = requests;
        _roles = roles;
        _notifier = notifier;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var due = await _requests.ListPendingPastExpiryAsync(now, ct);
        foreach (var request in due)
        {
            request.Expire(now);
            await _requests.SaveChangesAsync(ct);
            var role = await _roles.GetByIdAsync(request.RoleId, ct);
            await _notifier.ExpiredAsync(request, role?.Name ?? "role", ct);
        }
    }
}
