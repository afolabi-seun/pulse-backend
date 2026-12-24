using Asp.Versioning;
using Pulse.Api.Attributes;
using Pulse.Api.Authorization;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

/// <summary>The Approvals screen's third list: every pending sensitive-permission request across all roles,
/// in one place. Approving and rejecting go through the per-role permission-grants routes.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/permission-grant-requests")]
[Tags("Roles")]
[EngineerAuth]
[RequiresPermission("roles.manage", Scope.Organisation)]
public class PermissionGrantRequestsController : ControllerBase
{
    private readonly IMediator _mediator;

    public PermissionGrantRequestsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PendingGrantRequestDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListPending() =>
        (await _mediator.Send(new ListPendingGrantRequestsQuery())).ToActionResult();
}
