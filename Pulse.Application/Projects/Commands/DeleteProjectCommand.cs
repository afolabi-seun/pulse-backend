using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Projects.Commands;

public record DeleteProjectCommand(Guid ProjectId, Guid ActorId, string? IpAddress, string ActorRole = "") : IRequest<ServiceResult<bool>>;

public class DeleteProjectHandler : IRequestHandler<DeleteProjectCommand, ServiceResult<bool>>
{
    private readonly IProjectRepository _projects;
    private readonly ITaskRepository _tasks;
    private readonly IAuditLogRepository _audit;
    private readonly IProjectAccessPolicy _access;
    private readonly IRoleAccessResolver _roleAccess;

    public DeleteProjectHandler(IProjectRepository projects, ITaskRepository tasks, IAuditLogRepository audit,
        IProjectAccessPolicy access, IRoleAccessResolver roleAccess)
    {
        _projects = projects;
        _tasks = tasks;
        _audit = audit;
        _access = access;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<bool>> Handle(DeleteProjectCommand cmd, CancellationToken ct)
    {
        var project = await _projects.GetByIdAsync(cmd.ProjectId, ct);
        if (project is null)
            return ServiceResult<bool>.Fail("NOT_FOUND", "Project not found.");

        var resolved = await _roleAccess.ResolveAsync(cmd.ActorId, ct);
        var scope = resolved.TryGetValue("projects.delete", out var granted) ? granted : (Scope?)null;
        if (!await _access.CanAccessProjectAsync(project.Id, cmd.ActorId, cmd.ActorRole, scope, ct))
            return ServiceResult<bool>.Fail("FORBIDDEN", "You do not have access to this project.");

        var (tasks, _) = await _tasks.ListAsync(
            cmd.ProjectId, null, null, null, null, null, 1, null, ct: ct);

        if (tasks.Count > 0)
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION",
                "Cannot delete a project that has tasks. Archive it instead, or delete all tasks first.");

        _projects.Remove(project);
        await _projects.SaveChangesAsync(ct);
        await _audit.LogAsync("PROJECT_DELETED", cmd.ActorId, cmd.IpAddress,
            $"Deleted project {project.Id} ({project.Name})", ct);

        return ServiceResult<bool>.Ok(true);
    }
}
