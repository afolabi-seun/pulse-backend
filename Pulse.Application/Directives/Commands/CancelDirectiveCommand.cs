using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Notifications;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-06: the assigner cancels a directive. DR-06's "asks whether to leave linked tasks
/// open or archive them" depends on task linking, a later phase — nothing is linked yet in this
/// phase to ask about. Assigner-only.</summary>
public record CancelDirectiveCommand(Guid DirectiveId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class CancelDirectiveHandler : IRequestHandler<CancelDirectiveCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;

    public CancelDirectiveHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments,
        IAuditLogRepository audit, INotificationDispatcher dispatcher)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
        _dispatcher = dispatcher;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(CancelDirectiveCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!DirectivePolicy.IsAssigner(directive, cmd.ActorId))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assigner can cancel it.");

        try
        {
            directive.Cancel(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_CANCELLED", cmd.ActorId, cmd.IpAddress, $"Directive '{directive.Id}' cancelled.", ct);

        await DirectiveNotifications.NotifyAssigneeSideAsync(directive, NotificationKind.DirectiveCancelled, $"Directive cancelled: {directive.Title}",
            recipient => $"""
                <p>Hi {WebUtility.HtmlEncode(recipient.Name)},</p>
                <p>The directive <strong>{WebUtility.HtmlEncode(directive.Title)}</strong> was cancelled.</p>
                """,
            _engineers, _departments, _dispatcher, ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
