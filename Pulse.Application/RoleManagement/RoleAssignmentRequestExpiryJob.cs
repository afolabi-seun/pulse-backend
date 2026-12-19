using Pulse.Application.Common.Interfaces;

namespace Pulse.Application.RoleManagement;

/// <summary>A role request left undecided for 7 calendar days expires, and the requester is told.</summary>
public class RoleAssignmentRequestExpiryJob : IRecurringJob
{
    private readonly IRoleAssignmentRequestRepository _requests;
    private readonly RoleAssignmentRequestNotifier _notifier;
    private readonly TimeProvider _clock;

    public RoleAssignmentRequestExpiryJob(
        IRoleAssignmentRequestRepository requests, RoleAssignmentRequestNotifier notifier, TimeProvider? clock = null)
    {
        _requests = requests;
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
            await _notifier.ExpiredAsync(request, ct);
        }
    }
}
