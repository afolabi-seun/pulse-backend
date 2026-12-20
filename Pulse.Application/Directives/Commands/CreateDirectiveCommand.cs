using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Directives;
using Pulse.Domain.Engineers;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-01: a Leadership member or the Operating Executive assigns a directive to another
/// of them — decision 1, "yes, in all directions." Reachable only via directives.create at
/// Organisation scope (Leadership, Operating Executive), enforced by DirectivesController's
/// [RequiresPermission] attribute.</summary>
public record CreateDirectiveCommand(
    string Title, string? Description, string? SuccessCriteria,
    Guid AssigneeEngineerId, DateOnly DueDate, DirectivePriority Priority,
    Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class CreateDirectiveHandler : IRequestHandler<CreateDirectiveCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;
    private readonly IAppSettings _settings;

    public CreateDirectiveHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments,
        IAuditLogRepository audit, INotificationDispatcher dispatcher, IAppSettings settings)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
        _dispatcher = dispatcher;
        _settings = settings;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(CreateDirectiveCommand cmd, CancellationToken ct)
    {
        var assignee = await _engineers.GetByIdAsync(cmd.AssigneeEngineerId, ct);
        if (assignee is null || !assignee.IsActive)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", "That person was not found, or is no longer active.");
        if (!await DirectiveAssignees.IsEligibleAsync(assignee.Id, _engineers, ct))
            return ServiceResult<DirectiveDto>.Fail("VALIDATION_ERROR", "A directive can only be assigned to a Leadership member or the Operating Executive.");

        Directive directive;
        try
        {
            directive = Directive.Create(cmd.Title, cmd.Description, cmd.SuccessCriteria, cmd.ActorId, cmd.AssigneeEngineerId, cmd.DueDate, cmd.Priority);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("VALIDATION_ERROR", ex.Message);
        }

        await _directives.AddAsync(directive, ct);
        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_CREATED", cmd.ActorId, cmd.IpAddress,
            $"Directive '{directive.Title}' ({directive.Id}) assigned to {assignee.Name}.", ct);

        await DirectiveNotifications.NotifyAssignedAsync(directive, assignee, cmd.ActorId, _engineers, _dispatcher, _settings, ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
