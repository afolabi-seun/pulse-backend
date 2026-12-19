using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Common;
using Pulse.Domain.Directives;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-06: the assigner can edit a directive's own details while it's still open.
/// Assigner-only.</summary>
public record EditDirectiveCommand(
    Guid DirectiveId, string Title, string? Description, string? SuccessCriteria,
    DateOnly DueDate, DirectivePriority Priority, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class EditDirectiveHandler : IRequestHandler<EditDirectiveCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;

    public EditDirectiveHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments, IAuditLogRepository audit)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(EditDirectiveCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!DirectivePolicy.IsAssigner(directive, cmd.ActorId))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assigner can edit it.");

        try
        {
            directive.UpdateDetails(cmd.Title, cmd.Description, cmd.SuccessCriteria, cmd.DueDate, cmd.Priority, cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_EDITED", cmd.ActorId, cmd.IpAddress, $"Directive '{directive.Id}' edited.", ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
