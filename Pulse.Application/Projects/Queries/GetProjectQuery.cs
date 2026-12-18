using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Projects.Queries;

public record GetProjectQuery(Guid ProjectId, Guid ActorId, string ActorRole) : IRequest<ServiceResult<ProjectDto>>;

public class GetProjectHandler : IRequestHandler<GetProjectQuery, ServiceResult<ProjectDto>>
{
    private readonly IProjectRepository _projects;
    private readonly IProjectAccessPolicy _access;
    private readonly IRoleAccessResolver _roleAccess;

    public GetProjectHandler(IProjectRepository projects, IProjectAccessPolicy access, IRoleAccessResolver roleAccess)
    {
        _projects = projects;
        _access = access;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<ProjectDto>> Handle(GetProjectQuery query, CancellationToken ct)
    {
        var project = await _projects.GetByIdAsync(query.ProjectId, ct);
        if (project is null)
            return ServiceResult<ProjectDto>.Fail("NOT_FOUND", $"Project '{query.ProjectId}' not found.");

        // Executive, HR, and Accountant are read-only and org-wide, but deliberately excluded from
        // the shared ProjectAccessPolicy's global roles — that policy also authorizes writes
        // (task/project create, update, delete), and none of the three must ever pass those.
        // Short-circuit here instead, in this read-only query only; RB-20 (Phase 2) only changes how
        // everyone else's access is resolved: "projects.view" permission+scope instead of a role name.
        if (!Roles.IsOrgReadOnlyViewer(query.ActorRole))
        {
            var resolved = await _roleAccess.ResolveAsync(query.ActorId, ct);
            var scope = resolved.TryGetValue("projects.view", out var granted) ? granted : (Scope?)null;
            if (!await _access.CanAccessProjectAsync(project.Id, query.ActorId, query.ActorRole, scope, ct))
                return ServiceResult<ProjectDto>.Fail("FORBIDDEN", "You do not have access to this project.");
        }

        return ServiceResult<ProjectDto>.Ok(ProjectDto.From(project));
    }
}
