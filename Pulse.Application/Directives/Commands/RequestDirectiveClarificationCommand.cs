using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Notifications;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-05: the assignee side's alternative to accepting — recorded as a note, the assigner
/// is notified and can reply (AnswerDirectiveClarificationCommand). Authorization is data-driven —
/// see DirectivePolicy — not a fixed role list.</summary>
public record RequestDirectiveClarificationCommand(Guid DirectiveId, string Note, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class RequestDirectiveClarificationHandler : IRequestHandler<RequestDirectiveClarificationCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;

    public RequestDirectiveClarificationHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments,
        IAuditLogRepository audit, INotificationDispatcher dispatcher)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
        _dispatcher = dispatcher;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(RequestDirectiveClarificationCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!await DirectivePolicy.IsAssigneeSideAsync(directive, cmd.ActorId, _departments, ct))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assignee can ask for clarification.");

        try
        {
            directive.RequestClarification(cmd.Note, cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_CLARIFICATION_REQUESTED", cmd.ActorId, cmd.IpAddress,
            $"Clarification requested on directive '{directive.Id}': {cmd.Note}", ct);

        await DirectiveNotifications.NotifyAssignerAsync(directive, NotificationKind.DirectiveNeedsClarification, $"Clarification requested: {directive.Title}",
            assigner => $"""
                <p>Hi {WebUtility.HtmlEncode(assigner.Name)},</p>
                <p>A clarification was requested on your directive <strong>{WebUtility.HtmlEncode(directive.Title)}</strong>:</p>
                <p>"{WebUtility.HtmlEncode(directive.ClarificationNote)}"</p>
                """,
            _engineers, _dispatcher, ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
