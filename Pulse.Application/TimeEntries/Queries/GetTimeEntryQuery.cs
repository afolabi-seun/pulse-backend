using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.TimeEntries.Queries;

public record GetTimeEntryQuery(Guid TimeEntryId, Guid ActorId, string ActorRole) : IRequest<ServiceResult<TimeEntryDto>>;

public class GetTimeEntryHandler : IRequestHandler<GetTimeEntryQuery, ServiceResult<TimeEntryDto>>
{
    private readonly ITimeEntryRepository _timeEntries;
    private readonly IEngineerRepository _engineers;
    private readonly ITeamRepository _teams;
    private readonly IRoleAccessResolver _roleAccess;

    public GetTimeEntryHandler(ITimeEntryRepository timeEntries, IEngineerRepository engineers, ITeamRepository teams,
        IRoleAccessResolver roleAccess)
    {
        _timeEntries = timeEntries;
        _engineers = engineers;
        _teams = teams;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<TimeEntryDto>> Handle(GetTimeEntryQuery query, CancellationToken ct)
    {
        var entry = await _timeEntries.GetByIdAsync(query.TimeEntryId, ct);
        if (entry is null)
            return ServiceResult<TimeEntryDto>.Fail("NOT_FOUND", $"Time entry '{query.TimeEntryId}' not found.");

        // RBAC port (RB-20): resolved "time.view" permission+scope, not a role-name check.
        var resolved = await _roleAccess.ResolveAsync(query.ActorId, ct);
        var scope = resolved.TryGetValue("time.view", out var granted) ? granted : (Scope?)null;
        if (!await TimeEntryVisibility.CanViewAsync(query.ActorId, entry.EngineerId, scope, _engineers, _teams, ct))
            return ServiceResult<TimeEntryDto>.Fail("FORBIDDEN", "You do not have access to this time entry.");

        return ServiceResult<TimeEntryDto>.Ok(TimeEntryDto.From(entry));
    }
}
