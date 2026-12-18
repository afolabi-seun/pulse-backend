using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Sprints.Commands;

public record DeleteSprintCommand(Guid SprintId, Guid ActorId, string? IpAddress, string ActorRole = "") : IRequest<ServiceResult<bool>>;

public class DeleteSprintHandler : IRequestHandler<DeleteSprintCommand, ServiceResult<bool>>
{
    private readonly ISprintRepository _sprints;
    private readonly IAuditLogRepository _audit;
    private readonly IProjectAccessPolicy _access;
    private readonly IRoleAccessResolver _roleAccess;

    public DeleteSprintHandler(ISprintRepository sprints, IAuditLogRepository audit, IProjectAccessPolicy access,
        IRoleAccessResolver roleAccess)
    {
        _sprints = sprints;
        _audit = audit;
        _access = access;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<bool>> Handle(DeleteSprintCommand cmd, CancellationToken ct)
    {
        var sprint = await _sprints.GetByIdAsync(cmd.SprintId, ct);
        if (sprint is null)
            return ServiceResult<bool>.Fail("NOT_FOUND", "Sprint not found.");

        // RBAC port (RB-20): resolved "sprints.delete" permission+scope, not a role-name allowlist.
        var resolved = await _roleAccess.ResolveAsync(cmd.ActorId, ct);
        var scope = resolved.TryGetValue("sprints.delete", out var granted) ? granted : (Scope?)null;
        if (!await _access.CanAccessTeamAsync(sprint.TeamId, cmd.ActorId, cmd.ActorRole, scope, ct))
            return ServiceResult<bool>.Fail("FORBIDDEN", "You do not have access to this sprint.");

        if (sprint.Status != Domain.Sprints.SprintStatus.Planning)
            return ServiceResult<bool>.Fail("BUSINESS_RULE_VIOLATION",
                "Only sprints in Planning status can be deleted.");

        await _sprints.RemoveAsync(sprint, ct);
        await _sprints.SaveChangesAsync(ct);
        await _audit.LogAsync("SPRINT_DELETED", cmd.ActorId, cmd.IpAddress,
            $"Deleted sprint {sprint.Id} ({sprint.Name})", ct);

        return ServiceResult<bool>.Ok(true);
    }
}
