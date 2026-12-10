using System.Text.Json;
using Pulse.Application.Auth;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Application.Projects;
using Pulse.Application.Tasks;
using Pulse.Domain.Engineers;
using Pulse.Domain.Notifications;
using Pulse.Domain.Permissions;
using Pulse.Domain.Projects;
using Pulse.Domain.Tasks;
using MediatR;

namespace Pulse.Application.Tasks.Commands;

public record CreateTaskCommand(
    string Title,
    string? Description,
    int? Points,
    DateOnly? DueDate,
    Guid ProjectId,
    Guid? AssigneeId,
    TaskType Type,
    Guid? EpicId,
    bool RequiresQa,
    Discipline? Discipline,
    Guid? ParentTaskId,
    Guid ActorId,
    string? IpAddress,
    string ActorRole = "",
    int? Priority = null,
    string? AcceptanceCriteria = null,
    string? ExternalReference = null,
    bool RequiresFrontendHandoff = false,
    bool Personal = false) : IRequest<ServiceResult<TaskDto>>;

public class CreateTaskHandler : IRequestHandler<CreateTaskCommand, ServiceResult<TaskDto>>
{
    private readonly ITaskRepository _tasks;
    private readonly IProjectRepository _projects;
    private readonly IEngineerRepository _engineers;
    private readonly IAuditLogRepository _audit;
    private readonly IProjectAccessPolicy _access;
    private readonly IAppSettings _settings;
    private readonly INotificationDispatcher _notify;
    private readonly Pulse.Application.Overwork.OverworkThresholds _thresholds;
    private readonly IRoleAccessResolver _roleAccess;

    public CreateTaskHandler(
        ITaskRepository tasks,
        IProjectRepository projects,
        IEngineerRepository engineers,
        IAuditLogRepository audit,
        IProjectAccessPolicy access,
        IAppSettings settings,
        INotificationDispatcher notify,
        Pulse.Application.Overwork.OverworkThresholds thresholds,
        IRoleAccessResolver roleAccess)
    {
        _thresholds = thresholds;
        _notify = notify;
        _tasks = tasks;
        _projects = projects;
        _engineers = engineers;
        _audit = audit;
        _access = access;
        _settings = settings;
        _roleAccess = roleAccess;
    }

    /// <summary>The caller's personal project, created (with them as its only member) the first time
    /// they make a personal task. Code is "P" + their initials, made unique like any project code.</summary>
    private async Task<Project?> GetOrCreatePersonalProjectAsync(Guid ownerId, CancellationToken ct)
    {
        var existing = await _projects.GetPersonalProjectAsync(ownerId, ct);
        if (existing is not null) return existing;

        var owner = await _engineers.GetByIdAsync(ownerId, ct);
        if (owner is null) return null;

        var initials = new string(owner.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0])).Where(char.IsLetterOrDigit).Take(3).ToArray());
        var code = ProjectCodeGenerator.MakeUnique($"P{(initials.Length == 0 ? "X" : initials)}",
            new HashSet<string>(await _projects.GetAllCodesAsync(ct)));

        var project = Project.CreatePersonal(ownerId, owner.Name, code);
        await _projects.AddAsync(project, ct);
        await _projects.SaveChangesAsync(ct);
        // Membership is what lets the owner (and nobody else) work in it — see ProjectAccessPolicy.
        await _projects.AddMemberAsync(project.Id, ownerId, ct);
        return project;
    }

    public async Task<ServiceResult<TaskDto>> Handle(CreateTaskCommand cmd, CancellationToken ct)
    {
        var resolved = await _roleAccess.ResolveAsync(cmd.ActorId, ct);

        var isPersonal = cmd.Personal;
        if (isPersonal)
        {
            // A personal task is a private to-do in the caller's own personal project, so it can be
            // assigned to them and logged against without belonging to any real project. Everything
            // that makes no sense for one (another assignee, estimate, epic, QA, hand-off) is dropped.
            // RBAC port (RB-20): resolved "tasks.personal" permission+scope, not a role-name allowlist.
            if (!(resolved.TryGetValue("tasks.personal", out var personalScope) && personalScope == Scope.Own))
                return ServiceResult<TaskDto>.Fail("FORBIDDEN", "Personal tasks are available to HR and Accountant.");

            var personal = await GetOrCreatePersonalProjectAsync(cmd.ActorId, ct);
            if (personal is null)
                return ServiceResult<TaskDto>.Fail("NOT_FOUND", "Engineer not found.");

            cmd = cmd with
            {
                ProjectId = personal.Id, AssigneeId = cmd.ActorId, Points = null, EpicId = null,
                ParentTaskId = null, RequiresQa = false, RequiresFrontendHandoff = false, Discipline = null,
                Personal = false,
            };
        }

        // Who plans the work: the PMO, team leads, department heads and the product roles. Engineers and designers create tasks only if the PMO has
        // allowed it, and then only for themselves (below); the read-only roles never do. Which projects someone may create in is still decided by the
        // project access rules in TaskCreationPolicy: a lead on their own team's projects, a head on their department's, the PMO and product roles
        // everywhere. A personal to-do (HR, Accountant) is handled above and is not affected.
        //
        // "plansWork" stays role-based — it decides the ASSIGNEE/POINTS SHAPE below (explicit vs.
        // locked to self/zero), a structural distinction unrelated to the access permission model.
        // RBAC port (RB-20): the actual ACCESS gate is resolved "tasks.create" permission+scope, with
        // OverworkThresholds.EngineersCanCreateTasks layered on top exactly as before — it's a runtime
        // toggle, not static role data, so it can't be folded into the seed.
        var plansWork = CapabilityRegistry.All[CapabilityRegistry.TeamLeadOrAbove].AllowedRoles.Contains(cmd.ActorRole);
        var mayFileOwn = _thresholds.EngineersCanCreateTasks && cmd.ActorRole is Roles.Engineer or Roles.Designer;
        var seededScope = resolved.TryGetValue("tasks.create", out var grantedScope) ? grantedScope : (Scope?)null;
        var effectiveScope = seededScope ?? (mayFileOwn ? Scope.Team : (Scope?)null);
        if (!isPersonal && effectiveScope is null)
            return ServiceResult<TaskDto>.Fail("FORBIDDEN",
                "Only the PMO, team leads and department heads can create tasks. Ask your team lead to add it, or add a checklist item to your own task.");

        // An engineer or designer who is allowed to create files the task for themselves, unestimated; their lead points it. A submitted assignee or
        // estimate is corrected rather than rejected, as the create page already locks both for them.
        var assigneeId = plansWork || isPersonal ? cmd.AssigneeId : cmd.ActorId;

        if (assigneeId.HasValue)
        {
            var engineer = await _engineers.GetByIdAsync(assigneeId.Value, ct);
            if (engineer is null || !engineer.IsActive)
                return ServiceResult<TaskDto>.Fail("BUSINESS_RULE_VIOLATION", "Assignee not found or inactive.");
        }

        // Points is optional — a task can be created ungroomed (0 points, the same sentinel
        // PromoteFromBacklogIfGroomed/SendToQa/MarkDone/AssignToSprint already treat as "not yet
        // estimated") and pointed later via Planning Poker or a quick edit, rather than forcing
        // whoever files it to guess a number up front.
        var points = plansWork || isPersonal ? cmd.Points ?? 0 : 0;

        var taskNumber = await _tasks.GetNextTaskNumberAsync(cmd.ProjectId, ct);

        var input = new TaskCreationInput(
            cmd.Title,
            cmd.Description is not null ? DescriptionSanitizer.Sanitize(cmd.Description) : null,
            cmd.AcceptanceCriteria is not null ? DescriptionSanitizer.Sanitize(cmd.AcceptanceCriteria) : null,
            points, cmd.DueDate, cmd.ProjectId, assigneeId, cmd.Type, cmd.EpicId,
            cmd.RequiresQa, cmd.Discipline, cmd.ParentTaskId, cmd.Priority, cmd.ActorId, cmd.ActorRole,
            taskNumber, cmd.ExternalReference?.Trim(), cmd.RequiresFrontendHandoff);

        var built = await TaskCreationPolicy.ValidateAndBuildAsync(input, _projects, _access, effectiveScope, ct);
        if (!built.IsSuccess)
            return ServiceResult<TaskDto>.Fail(built.ErrorCode!, built.ErrorMessage!);

        var task = built.Data!;
        if (isPersonal)
            task.ActivateAsPersonal(cmd.ActorId);
        await _tasks.AddAsync(task, ct);
        await _tasks.SaveChangesAsync(ct);

        // Assignment grants project access: ensure the assignee is a project member
        // (idempotent). Membership is additive — it is never removed on reassignment.
        if (assigneeId.HasValue)
            await _projects.AddMemberAsync(cmd.ProjectId, assigneeId.Value, ct);

        await _audit.LogAsync("TASK_CREATED", cmd.ActorId, cmd.IpAddress,
            $"Created task {task.Id} '{task.Title}' in project {cmd.ProjectId}", ct);

        var creator = await _engineers.GetByIdAsync(cmd.ActorId, ct);

        // Assigned at creation by someone else — notify in-app and by email, same as reassigning
        // an existing task already does (UpdateTaskCommand). A brand-new task landing in someone's
        // queue shouldn't be silent just because it happened at creation instead of a later edit.
        if (assigneeId.HasValue && assigneeId.Value != cmd.ActorId)
        {
            await _notify.NotifyAsync(assigneeId.Value, NotificationKind.TaskAssigned, JsonSerializer.Serialize(new { taskId = task.Id, taskTitle = task.Title }), ct: ct);

            var newAssignee = await _engineers.GetByIdAsync(assigneeId.Value, ct);
            if (newAssignee is not null)
            {
                var taskLink = $"{_settings.AppBaseUrl}/tasks/{task.Id}";
                var body = $"""
                    <p>Hi {newAssignee.Name},</p>
                    <p>A task has been assigned to you: <strong>{task.Title}</strong>.</p>
                    {(task.DueDate.HasValue ? $"<p>Due date: <strong>{task.DueDate.Value:D}</strong></p>" : "")}
                    {EmailTemplate.Button(taskLink, "View task")}
                    {EmailTemplate.Muted("This notification was sent because you were assigned to this task.")}
                    """;
                await _notify.EmailAsync(newAssignee.Id, NotificationKind.TaskAssigned, new NotificationEmail(newAssignee.Email, $"Task assigned: {task.Title}", EmailTemplate.Layout(body)), ct);
            }
        }

        return ServiceResult<TaskDto>.Ok(TaskDto.From(task, creatorName: creator?.Name));
    }
}
