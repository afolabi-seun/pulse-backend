using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Epics;
using Pulse.Domain.Common;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Tasks.Commands;

public record ClearBlockerCommand(
    Guid TaskId,
    Guid ActorId,
    string? IpAddress,
    string ActorRole = "") : IRequest<ServiceResult<TaskDto>>;

public class ClearBlockerHandler : IRequestHandler<ClearBlockerCommand, ServiceResult<TaskDto>>
{
    private readonly ITaskRepository _tasks;
    private readonly IAuditLogRepository _audit;
    private readonly IEpicRepository _epics;
    private readonly IProjectAccessPolicy _access;
    private readonly IRoleAccessResolver _roleAccess;

    public ClearBlockerHandler(ITaskRepository tasks, IAuditLogRepository audit, IEpicRepository epics, IProjectAccessPolicy access,
        IRoleAccessResolver roleAccess)
    {
        _tasks = tasks;
        _audit = audit;
        _epics = epics;
        _access = access;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<TaskDto>> Handle(ClearBlockerCommand cmd, CancellationToken ct)
    {
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return ServiceResult<TaskDto>.Fail("NOT_FOUND", $"Task '{cmd.TaskId}' not found.");

        // RBAC port (RB-20): resolved "tasks.edit" permission+scope, not a role-name check.
        var resolved = await _roleAccess.ResolveAsync(cmd.ActorId, ct);
        var scope = resolved.TryGetValue("tasks.edit", out var granted) ? granted : (Scope?)null;
        if (task.AssigneeId != cmd.ActorId
            && !await _access.CanAccessProjectAsync(task.ProjectId, cmd.ActorId, cmd.ActorRole, scope, ct))
            return ServiceResult<TaskDto>.Fail("FORBIDDEN", "You do not have access to this task.");

        try
        {
            task.ClearBlocker(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<TaskDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _tasks.SaveChangesAsync(ct);
        await EpicStatusRollUp.ApplyAsync(task.EpicId, _tasks, _epics, ct);

        await _audit.LogAsync("BLOCKER_CLEARED", cmd.ActorId, cmd.IpAddress,
            $"Blocker cleared on task {task.Id}", ct);

        return ServiceResult<TaskDto>.Ok(TaskDto.From(task));
    }
}
