using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Tasks;
using Pulse.Domain.Common;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>BD-01/02: a department head (or, for a peer-assigned directive, its own assignee —
/// section 5.3, "may break it down into tasks if they have access to a project") links an existing
/// task to a directive they're the assignee side of. Authorization is data-driven — DirectivePolicy
/// (is the actor the directive's assignee side) AND the actor's own real tasks.edit access to the
/// task itself (ProjectAccessPolicy, same resolved-scope shape as UpdateTaskCommand) — not a fixed
/// role list, so there's no [RequiresPermission] on the controller action.
///
/// BD-04: when the task's current due date is already past the directive's, a reason is required —
/// recorded on the task's own history (same field PulseTask.SetDirectiveId writes), not a
/// separate record.</summary>
public record LinkTaskToDirectiveCommand(Guid TaskId, Guid DirectiveId, string? Reason, Guid ActorId, string ActorRole, string? IpAddress)
    : IRequest<ServiceResult<TaskDto>>;

public class LinkTaskToDirectiveHandler : IRequestHandler<LinkTaskToDirectiveCommand, ServiceResult<TaskDto>>
{
    private readonly ITaskRepository _tasks;
    private readonly IDirectiveRepository _directives;
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;
    private readonly IProjectRepository _projects;
    private readonly IProjectAccessPolicy _access;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;

    public LinkTaskToDirectiveHandler(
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

    public async Task<ServiceResult<TaskDto>> Handle(LinkTaskToDirectiveCommand cmd, CancellationToken ct)
    {
        var task = await _tasks.GetByIdAsync(cmd.TaskId, ct);
        if (task is null)
            return ServiceResult<TaskDto>.Fail("NOT_FOUND", $"Task '{cmd.TaskId}' not found.");

        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<TaskDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!await DirectivePolicy.IsAssigneeSideAsync(directive, cmd.ActorId, _departments, ct))
            return ServiceResult<TaskDto>.Fail("FORBIDDEN", "Only the directive's assignee can link tasks to it.");

        var resolved = await _roleAccess.ResolveAsync(cmd.ActorId, ct);
        var scope = resolved.TryGetValue("tasks.edit", out var granted) ? granted : (Scope?)null;
        if (!await _access.CanAccessTaskAsync(cmd.TaskId, cmd.ActorId, cmd.ActorRole, scope, ct))
            return ServiceResult<TaskDto>.Fail("FORBIDDEN", "You do not have access to this task.");

        var reason = cmd.Reason?.Trim();
        if (task.DueDate.HasValue && task.DueDate.Value > directive.DueDate)
        {
            if (string.IsNullOrEmpty(reason))
                return ServiceResult<TaskDto>.Fail("VALIDATION_ERROR",
                    "This task is due after the directive. A reason is required to link it anyway.");
            if (reason.Length > 500)
                return ServiceResult<TaskDto>.Fail("VALIDATION_ERROR", "The reason must be 500 characters or fewer.");
        }

        try
        {
            task.SetDirectiveId(cmd.DirectiveId, cmd.ActorId, reason);
        }
        catch (DomainException ex)
        {
            return ServiceResult<TaskDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _tasks.SaveChangesAsync(ct);

        await _audit.LogAsync("TASK_LINKED_TO_DIRECTIVE", cmd.ActorId, cmd.IpAddress,
            $"Task '{task.Id}' linked to directive '{directive.Id}'.", ct);

        var project = await _projects.GetByIdAsync(task.ProjectId, ct);
        var assignee = task.AssigneeId.HasValue ? await _engineers.GetByIdAsync(task.AssigneeId.Value, ct) : null;
        return ServiceResult<TaskDto>.Ok(TaskDto.From(task, project?.Name, assignee?.Name, directiveTitle: directive.Title));
    }
}
