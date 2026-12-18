using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Epics;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Epics.Commands;

public record UpdateEpicCommand(
    Guid Id,
    string? Title,
    string? Description,
    string? AcceptanceCriteria,
    string? Status,
    int? Order,
    Guid? SprintId,
    bool? RemoveFromSprint,
    Guid ActorId,
    string? IpAddress,
    string ActorRole = "") : IRequest<ServiceResult<EpicDto>>;

public class UpdateEpicHandler : IRequestHandler<UpdateEpicCommand, ServiceResult<EpicDto>>
{
    private readonly IEpicRepository _epics;
    private readonly IAuditLogRepository _audit;
    private readonly IProjectAccessPolicy _access;
    private readonly IRoleAccessResolver _roleAccess;

    public UpdateEpicHandler(IEpicRepository epics, IAuditLogRepository audit, IProjectAccessPolicy access, IRoleAccessResolver roleAccess)
    {
        _epics = epics;
        _audit = audit;
        _access = access;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<EpicDto>> Handle(UpdateEpicCommand cmd, CancellationToken ct)
    {
        var epic = await _epics.GetByIdAsync(cmd.Id, ct);
        if (epic is null) return ServiceResult<EpicDto>.Fail("NOT_FOUND", "Epic not found.");

        var resolved = await _roleAccess.ResolveAsync(cmd.ActorId, ct);
        var scope = resolved.TryGetValue("epics.manage", out var granted) ? granted : (Scope?)null;
        if (!await _access.CanAccessProjectAsync(epic.ProjectId, cmd.ActorId, cmd.ActorRole, scope, ct))
            return ServiceResult<EpicDto>.Fail("FORBIDDEN", "You do not have access to this epic.");

        if (cmd.Title is not null || cmd.Order is not null || cmd.Description is not null || cmd.AcceptanceCriteria is not null)
            epic.Update(
                cmd.Title?.Trim() ?? epic.Title,
                cmd.Description is not null ? DescriptionSanitizer.Sanitize(cmd.Description) : epic.Description,
                cmd.AcceptanceCriteria is not null ? DescriptionSanitizer.Sanitize(cmd.AcceptanceCriteria) : epic.AcceptanceCriteria,
                cmd.Order ?? epic.Order);

        if (cmd.Status is not null && Enum.TryParse<EpicStatus>(cmd.Status, ignoreCase: true, out var status))
            epic.SetStatus(status);

        if (cmd.RemoveFromSprint == true)
            epic.RemoveFromSprint();
        else if (cmd.SprintId.HasValue)
            epic.AssignToSprint(cmd.SprintId.Value);

        await _epics.SaveChangesAsync(ct);
        await _audit.LogAsync("EPIC_UPDATED", cmd.ActorId, cmd.IpAddress,
            $"Updated epic {epic.Id} '{epic.Title}'", ct);

        return ServiceResult<EpicDto>.Ok(EpicDto.From(epic));
    }
}
