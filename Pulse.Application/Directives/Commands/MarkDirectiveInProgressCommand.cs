using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Common;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>The assignee side's manual path to In progress (decision table 5.2) — the system's own
/// "first linked task starts" path depends on task linking, a later phase. Authorization is
/// data-driven, see DirectivePolicy.</summary>
public record MarkDirectiveInProgressCommand(Guid DirectiveId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class MarkDirectiveInProgressHandler : IRequestHandler<MarkDirectiveInProgressCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;

    public MarkDirectiveInProgressHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments, IAuditLogRepository audit)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(MarkDirectiveInProgressCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!await DirectivePolicy.IsAssigneeSideAsync(directive, cmd.ActorId, _departments, ct))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assignee can start work on it.");

        try
        {
            directive.MarkInProgress(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_IN_PROGRESS", cmd.ActorId, cmd.IpAddress, $"Directive '{directive.Id}' marked in progress.", ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
