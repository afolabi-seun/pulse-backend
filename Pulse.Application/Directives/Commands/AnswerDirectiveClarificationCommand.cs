using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Notifications;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-05: the assigner answers a pending clarification request, returning the directive
/// to Assigned. Assigner-only — authorization is data-driven, see DirectivePolicy.</summary>
public record AnswerDirectiveClarificationCommand(Guid DirectiveId, string Answer, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class AnswerDirectiveClarificationHandler : IRequestHandler<AnswerDirectiveClarificationCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;

    public AnswerDirectiveClarificationHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments,
        IAuditLogRepository audit, INotificationDispatcher dispatcher)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
        _dispatcher = dispatcher;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(AnswerDirectiveClarificationCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!DirectivePolicy.IsAssigner(directive, cmd.ActorId))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assigner can answer a clarification request.");

        try
        {
            directive.AnswerClarification(cmd.Answer, cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_CLARIFICATION_ANSWERED", cmd.ActorId, cmd.IpAddress,
            $"Clarification answered on directive '{directive.Id}': {cmd.Answer}", ct);

        await DirectiveNotifications.NotifyAssigneeSideAsync(directive, NotificationKind.DirectiveClarificationAnswered, $"Clarification answered: {directive.Title}",
            recipient => $"""
                <p>Hi {WebUtility.HtmlEncode(recipient.Name)},</p>
                <p>Your question on <strong>{WebUtility.HtmlEncode(directive.Title)}</strong> was answered:</p>
                <p>"{WebUtility.HtmlEncode(cmd.Answer)}"</p>
                """,
            _engineers, _departments, _dispatcher, ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
