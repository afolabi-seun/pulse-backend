using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Notifications;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>Decision table 5.2: the assignee marks a directive done (for a department-assigned
/// directive, that's its target department's head — BD-08). Doesn't yet gate on "all linked tasks
/// done" (BD-06/08's prompt) — task linking is a later phase, so nothing is linked in this phase to
/// gate on. Authorization is data-driven, see DirectivePolicy.</summary>
public record MarkDirectiveDoneCommand(Guid DirectiveId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class MarkDirectiveDoneHandler : IRequestHandler<MarkDirectiveDoneCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;

    public MarkDirectiveDoneHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments,
        IAuditLogRepository audit, INotificationDispatcher dispatcher)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
        _dispatcher = dispatcher;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(MarkDirectiveDoneCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!await DirectivePolicy.IsAssigneeSideAsync(directive, cmd.ActorId, _departments, ct))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assignee can mark it done.");

        try
        {
            directive.MarkDone(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_DONE", cmd.ActorId, cmd.IpAddress, $"Directive '{directive.Id}' marked done.", ct);

        await DirectiveNotifications.NotifyAssignerAsync(directive, NotificationKind.DirectiveDone, $"Directive done: {directive.Title}",
            assigner => $"""
                <p>Hi {WebUtility.HtmlEncode(assigner.Name)},</p>
                <p>Your directive <strong>{WebUtility.HtmlEncode(directive.Title)}</strong> was marked done. You can reopen it within 7 days if needed.</p>
                """,
            _engineers, _dispatcher, ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
