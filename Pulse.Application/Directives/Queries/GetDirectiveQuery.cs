using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Directives;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Directives.Queries;

/// <summary>NT-04: a directive is visible only to its assigner, its assignee side, or a role with
/// Organisation-scope directives.view (Leadership, Operating Executive) — unlike most read
/// endpoints in this codebase, Executive deliberately does NOT see directives at all (RL-03), so
/// this never routes through the shared IsOrgReadOnlyViewer bypass. Reachability itself depends on
/// whatever scope the actor's role resolves to for directives.view — no row at all means
/// unreachable — so there's no fixed [RequiresPermission] floor at the controller, same as
/// GetSprintQuery/GetWikiPageQuery.</summary>
public record GetDirectiveQuery(Guid DirectiveId, Guid ActorId) : IRequest<ServiceResult<DirectiveDetailDto>>;

public class GetDirectiveHandler : IRequestHandler<GetDirectiveQuery, ServiceResult<DirectiveDetailDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly ITaskRepository _tasks;
    private readonly IRoleAccessResolver _roleAccess;

    public GetDirectiveHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments,
        ITaskRepository tasks, IRoleAccessResolver roleAccess)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _tasks = tasks;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<DirectiveDetailDto>> Handle(GetDirectiveQuery query, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(query.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDetailDto>.Fail("NOT_FOUND", $"Directive '{query.DirectiveId}' not found.");

        var resolved = await _roleAccess.ResolveAsync(query.ActorId, ct);
        if (!resolved.TryGetValue("directives.view", out var scope))
            return ServiceResult<DirectiveDetailDto>.Fail("FORBIDDEN", "You do not have access to directives.");

        var canView = scope switch
        {
            Scope.Organisation => true,
            Scope.Department => directive.AssignedToDepartmentId is Guid deptId
                && (await _departments.GetByIdAsync(deptId, ct))?.HeadId == query.ActorId,
            _ => false,
        };

        if (!canView)
            return ServiceResult<DirectiveDetailDto>.Fail("FORBIDDEN", "You do not have access to this directive.");

        var dto = await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct);
        var history = await DirectiveNaming.ToHistoryDtosAsync(directive.History, _engineers, ct);
        var linkedTasks = await DirectiveNaming.ToLinkedTaskDtosAsync(query.DirectiveId, _tasks, _engineers, ct);
        var progress = DirectiveProgressDto.From(linkedTasks);
        var actions = await BuildActionsAsync(directive, query.ActorId, ct);
        return ServiceResult<DirectiveDetailDto>.Ok(new DirectiveDetailDto(dto, history, progress, linkedTasks, actions));
    }

    /// <summary>Convenience flags only — a UI affordance, not the real authorization (every
    /// command re-checks DirectivePolicy/status itself). The 7-day reopen window is duplicated
    /// here from Directive.Reopen's own literal rather than exposed from the entity, since getting
    /// this flag wrong only shows or hides a button a moment early/late; the command is what
    /// actually enforces it.</summary>
    private async Task<DirectiveActionsDto> BuildActionsAsync(Directive directive, Guid actorId, CancellationToken ct)
    {
        var isAssigner = DirectivePolicy.IsAssigner(directive, actorId);
        var isAssigneeSide = await DirectivePolicy.IsAssigneeSideAsync(directive, actorId, _departments, ct);
        var isOpen = directive.Status is not (DirectiveStatus.Done or DirectiveStatus.Cancelled);

        return new DirectiveActionsDto(
            CanAccept: isAssigneeSide && directive.Status == DirectiveStatus.Assigned,
            CanRequestClarification: isAssigneeSide && directive.Status == DirectiveStatus.Assigned,
            CanAnswerClarification: isAssigner && directive.Status == DirectiveStatus.NeedsClarification,
            CanMarkInProgress: isAssigneeSide && directive.Status == DirectiveStatus.Accepted,
            CanMarkDone: isAssigneeSide && directive.Status is DirectiveStatus.Accepted or DirectiveStatus.InProgress,
            CanReopen: isAssigner && directive.Status == DirectiveStatus.Done
                && directive.DoneAt is DateTime doneAt && DateTime.UtcNow - doneAt <= TimeSpan.FromDays(7),
            CanEdit: isAssigner && isOpen,
            CanReassign: isAssigner && isOpen,
            CanCancel: isAssigner && isOpen,
            CanManageLinkedTasks: isAssigneeSide && isOpen);
    }
}
