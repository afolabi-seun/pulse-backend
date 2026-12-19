using System.Security.Claims;
using Asp.Versioning;
using Pulse.Api.Attributes;
using Pulse.Api.Authorization;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.RoleManagement.Commands;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

/// <summary>The Approvals screen's second list: sensitive roles waiting to be given to someone.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/role-assignment-requests")]
[Tags("Roles")]
[EngineerAuth]
[RequiresPermission("roles.manage", Scope.Organisation)]
public class RoleAssignmentRequestsController : ControllerBase
{
    private readonly IMediator _mediator;

    public RoleAssignmentRequestsController(IMediator mediator) => _mediator = mediator;

    public record RejectRoleRequest(string? Reason);

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PendingRoleAssignmentRequestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListPending() =>
        (await _mediator.Send(new ListPendingRoleAssignmentRequestsQuery())).ToActionResult();

    /// <summary>Gives the role. Neither the requester nor the person receiving it may approve.</summary>
    [HttpPost("{requestId:guid}/approve")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(Guid requestId) =>
        (await _mediator.Send(new ApproveRoleAssignmentCommand(requestId, GetActorId(), GetIp()))).ToActionResult();

    [HttpPost("{requestId:guid}/reject")]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(Guid requestId, [FromBody] RejectRoleRequest request) =>
        (await _mediator.Send(new RejectRoleAssignmentCommand(requestId, request.Reason, GetActorId(), GetIp()))).ToActionResult();

    private Guid GetActorId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? GetIp() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
