using Asp.Versioning;
using Pulse.Api.Attributes;
using Pulse.Api.Authorization;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.RoleManagement;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

/// <summary>Read-only view of the organization's roles (RBAC port of Cadence's RolesController;
/// Pulse has no role editing yet).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/roles")]
[Tags("Roles")]
[EngineerAuth]
[RequiresPermission("roles.view", Scope.Organisation)]
public class RolesController : ControllerBase
{
    private readonly IMediator _mediator;

    public RolesController(IMediator mediator) => _mediator = mediator;

    /// <summary>Returns every role together with its permission grants and holder count.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoleDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListRoles() =>
        (await _mediator.Send(new ListRolesQuery())).ToActionResult();

    /// <summary>Returns the people who currently hold a role — the list behind its holder count.</summary>
    [HttpGet("{roleId:guid}/holders")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoleHolderDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListRoleHolders(Guid roleId) =>
        (await _mediator.Send(new ListRoleHoldersQuery(roleId))).ToActionResult();
}
