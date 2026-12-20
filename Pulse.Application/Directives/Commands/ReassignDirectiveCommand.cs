using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Engineers;
using Pulse.Domain.Notifications;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-06: the assigner reassigns a directive — to a different peer (NewAssigneeEngineerId)
/// or a different department (NewDepartmentId), mutually exclusive, matching Create's own two
/// targeting shapes. Assigner-only.</summary>
public record ReassignDirectiveCommand(
    Guid DirectiveId, Guid? NewAssigneeEngineerId, Guid? NewDepartmentId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class ReassignDirectiveHandler : IRequestHandler<ReassignDirectiveCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;
    private readonly IAppSettings _settings;

    public ReassignDirectiveHandler(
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

    public async Task<ServiceResult<DirectiveDto>> Handle(ReassignDirectiveCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!DirectivePolicy.IsAssigner(directive, cmd.ActorId))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assigner can reassign it.");

        if (cmd.NewAssigneeEngineerId.HasValue == cmd.NewDepartmentId.HasValue)
            return ServiceResult<DirectiveDto>.Fail("VALIDATION_ERROR", "Exactly one of a new assignee or a new department is required.");

        Engineer? newAssignee = null;
        Domain.Departments.Department? newDepartment = null;

        if (cmd.NewAssigneeEngineerId is Guid peerId)
        {
            newAssignee = await _engineers.GetByIdAsync(peerId, ct);
            if (newAssignee is null || !newAssignee.IsActive)
                return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", "That person was not found, or is no longer active.");
            if (!await DirectiveAssignees.IsEligibleAsync(newAssignee.Id, _engineers, ct))
                return ServiceResult<DirectiveDto>.Fail("VALIDATION_ERROR", "A directive can only be assigned to a Leadership member or the Operating Executive.");
        }
        else
        {
            newDepartment = await _departments.GetByIdAsync(cmd.NewDepartmentId!.Value, ct);
            if (newDepartment is null)
                return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Department '{cmd.NewDepartmentId}' not found.");
            if (!newDepartment.IsActive)
                return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", $"Department '{newDepartment.Name}' is not active.");
            if (newDepartment.HeadId is null)
                return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", $"Department '{newDepartment.Name}' has no head and cannot receive directives.");
            newAssignee = await _engineers.GetByIdAsync(newDepartment.HeadId.Value, ct);
        }

        try
        {
            if (cmd.NewAssigneeEngineerId is Guid engineerId)
                directive.ReassignToEngineer(engineerId, cmd.ActorId);
            else
                directive.ReassignToDepartment(cmd.NewDepartmentId!.Value, cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_REASSIGNED", cmd.ActorId, cmd.IpAddress,
            $"Directive '{directive.Id}' reassigned to {(newDepartment is not null ? $"department '{newDepartment.Name}'" : newAssignee?.Name)}.", ct);

        if (newAssignee is not null)
            await DirectiveNotifications.NotifyAssignedAsync(directive, newAssignee, cmd.ActorId, _engineers, _dispatcher, _settings, ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
