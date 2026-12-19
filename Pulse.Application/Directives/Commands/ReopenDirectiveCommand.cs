using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Common;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>Decision table 5.2: the assigner can reopen a done directive within 7 days — the
/// window itself is enforced by Directive.Reopen. Assigner-only.</summary>
public record ReopenDirectiveCommand(Guid DirectiveId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class ReopenDirectiveHandler : IRequestHandler<ReopenDirectiveCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;

    public ReopenDirectiveHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments, IAuditLogRepository audit)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(ReopenDirectiveCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!DirectivePolicy.IsAssigner(directive, cmd.ActorId))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assigner can reopen it.");

        try
        {
            directive.Reopen(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_REOPENED", cmd.ActorId, cmd.IpAddress, $"Directive '{directive.Id}' reopened.", ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
