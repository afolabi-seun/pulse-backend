using System.Net;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Notifications;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-05: the assignee side accepts. Authorization is data-driven — see
/// DirectivePolicy — not a fixed role list, same deliberate omission as TasksController's
/// PR-approval actions (no [RequiresPermission] on the controller action).</summary>
public record AcceptDirectiveCommand(Guid DirectiveId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<DirectiveDto>>;

public class AcceptDirectiveHandler : IRequestHandler<AcceptDirectiveCommand, ServiceResult<DirectiveDto>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;

    public AcceptDirectiveHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments,
        IAuditLogRepository audit, INotificationDispatcher dispatcher)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _audit = audit;
        _dispatcher = dispatcher;
    }

    public async Task<ServiceResult<DirectiveDto>> Handle(AcceptDirectiveCommand cmd, CancellationToken ct)
    {
        var directive = await _directives.GetByIdAsync(cmd.DirectiveId, ct);
        if (directive is null)
            return ServiceResult<DirectiveDto>.Fail("NOT_FOUND", $"Directive '{cmd.DirectiveId}' not found.");

        if (!await DirectivePolicy.IsAssigneeSideAsync(directive, cmd.ActorId, _departments, ct))
            return ServiceResult<DirectiveDto>.Fail("FORBIDDEN", "Only the directive's assignee can accept it.");

        try
        {
            directive.Accept(cmd.ActorId);
        }
        catch (DomainException ex)
        {
            return ServiceResult<DirectiveDto>.Fail("BUSINESS_RULE_VIOLATION", ex.Message);
        }

        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_ACCEPTED", cmd.ActorId, cmd.IpAddress, $"Directive '{directive.Id}' accepted.", ct);

        await DirectiveNotifications.NotifyAssignerAsync(directive, NotificationKind.DirectiveAccepted, $"Directive accepted: {directive.Title}",
            assigner => $"""
                <p>Hi {WebUtility.HtmlEncode(assigner.Name)},</p>
                <p>Your directive <strong>{WebUtility.HtmlEncode(directive.Title)}</strong> was accepted.</p>
                """,
            _engineers, _dispatcher, ct);

        return ServiceResult<DirectiveDto>.Ok(await DirectiveNaming.ToDtoAsync(directive, _engineers, _departments, ct));
    }
}
