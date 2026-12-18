using System.Text;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.CheckIns.Queries;

public record ListCheckInsQuery(
    Guid ActorId,
    string ActorRole,
    Guid? EngineerId,
    int Limit,
    string? Cursor) : IRequest<ServiceResult<PagedResultDto<CheckInDto>>>;

public class ListCheckInsHandler : IRequestHandler<ListCheckInsQuery, ServiceResult<PagedResultDto<CheckInDto>>>
{
    private readonly ICheckInRepository  _checkIns;
    private readonly IEngineerRepository _engineers;
    private readonly ITeamRepository     _teams;
    private readonly IRoleAccessResolver _roleAccess;

    public ListCheckInsHandler(ICheckInRepository checkIns, IEngineerRepository engineers, ITeamRepository teams,
        IRoleAccessResolver roleAccess)
    {
        _checkIns  = checkIns;
        _engineers = engineers;
        _teams     = teams;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<PagedResultDto<CheckInDto>>> Handle(ListCheckInsQuery query, CancellationToken ct)
    {
        // Individual contributors can only view their own check-in history
        var targetEngineerId = query.ActorRole is Roles.Engineer or Roles.Designer
            ? query.ActorId
            : query.EngineerId ?? query.ActorId;

        // RBAC port (RB-20): resolved "checkins.view" permission+scope, not a role-name check.
        var resolved = await _roleAccess.ResolveAsync(query.ActorId, ct);
        var scope = resolved.TryGetValue("checkins.view", out var granted) ? granted : (Scope?)null;
        if (!await CheckInVisibility.CanViewAsync(query.ActorId, targetEngineerId, scope, _engineers, _teams, ct))
            return ServiceResult<PagedResultDto<CheckInDto>>.Fail("FORBIDDEN", "You do not have access to this engineer's check-ins.");

        var limit = Math.Clamp(query.Limit, 1, 100);
        var raw = await _checkIns.GetByEngineerAsync(targetEngineerId, limit + 1, query.Cursor, ct);

        var hasMore = raw.Count > limit;
        var page = hasMore ? raw.Take(limit).ToList() : raw.ToList();

        string? nextCursor = null;
        if (hasMore)
        {
            var last = page[^1];
            nextCursor = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{last.Date:O}|{last.Id}"));
        }

        return ServiceResult<PagedResultDto<CheckInDto>>.Ok(
            new PagedResultDto<CheckInDto>(page.Select(CheckInDto.From).ToList(), nextCursor, hasMore));
    }
}
