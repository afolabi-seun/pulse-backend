using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Tasks;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>Removes a task's directive link — same authorization shape as
/// LinkTaskToDirectiveCommand: the directive's assignee side, AND the actor's own real tasks.edit
/// access to the task.</summary>
public record UnlinkTaskFromDirectiveCommand(Guid TaskId, Guid ActorId, string ActorRole, string? IpAddress) : IRequest<ServiceResult<TaskDto>>;

public class UnlinkTaskFromDirectiveHandler : IRequestHandler<UnlinkTaskFromDirectiveCommand, ServiceResult<TaskDto>>
{
    private readonly ITaskRepository _tasks;
    private readonly IDirectiveRepository _directives;
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;
    private readonly IProjectRepository _projects;
    private readonly IProjectAccessPolicy _access;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;

    public UnlinkTaskFromDirectiveHandler(
        ITaskRepository tasks, IDirectiveRepository directives, IDepartmentRepository departments, IEngineerRepository engineers,
        IProjectRepository projects, IProjectAccessPolicy access, IRoleAccessResolver roleAccess, IAuditLogRepository audit)
    {
        _tasks = tasks;
        _directives = directives;
        _departments = departments;
        _engineers = engineers;
        _projects = projects;
        _access = access;
        _roleAccess = roleAccess;
        _audit = audit;
    }

    public async Task<ServiceResult<TaskDto>> Handle(UnlinkTaskFromDirectiveCommand cmd, CancellationToken ct)
    {
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return ServiceResult<TaskDto>.Fail("NOT_FOUND", $"Task '{cmd.TaskId}' not found.");

        if (task.DirectiveId is not Guid directiveId)
            return ServiceResult<TaskDto>.Fail("BUSINESS_RULE_VIOLATION", "This task is not linked to a directive.");

        var directive = await _directives.GetByIdAsync(directiveId, ct);
        if (directive is not null && !await DirectivePolicy.IsAssigneeSideAsync(directive, cmd.ActorId, _departments, ct))
            return ServiceResult<TaskDto>.Fail("FORBIDDEN", "Only the directive's assignee can unlink tasks from it.");

        var resolved = await _roleAccess.ResolveAsync(cmd.ActorId, ct);
        var scope = resolved.TryGetValue("tasks.edit", out var granted) ? granted : (Scope?)null;
        if (!await _access.CanAccessTaskAsync(cmd.TaskId, cmd.ActorId, cmd.ActorRole, scope, ct))
            return ServiceResult<TaskDto>.Fail("FORBIDDEN", "You do not have access to this task.");

        task.SetDirectiveId(null, cmd.ActorId);
        await _tasks.SaveChangesAsync(ct);

        await _audit.LogAsync("TASK_UNLINKED_FROM_DIRECTIVE", cmd.ActorId, cmd.IpAddress, $"Task '{task.Id}' unlinked from directive '{directiveId}'.", ct);

        var project = await _projects.GetByIdAsync(task.ProjectId, ct);
        var assignee = task.AssigneeId.HasValue ? await _engineers.GetByIdAsync(task.AssigneeId.Value, ct) : null;
        return ServiceResult<TaskDto>.Ok(TaskDto.From(task, project?.Name, assignee?.Name));
    }
}
