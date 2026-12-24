using System.Security.Claims;
using Asp.Versioning;
using Pulse.Api.Attributes;
using Pulse.Api.Authorization;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.RoleManagement;
using Pulse.Application.RoleManagement.Commands;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

/// <summary>The organization's roles: who can see them (roles.view) and who can create and edit them
/// (roles.manage). The permission is declared per action, not on the class — an attribute on the class
/// would AND with each action's own and lock out anyone who can edit roles but was not given the view.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/roles")]
[Tags("Roles")]
[EngineerAuth]
public class RolesController : ControllerBase
{
    private readonly IMediator _mediator;

    public RolesController(IMediator mediator) => _mediator = mediator;

    /// <summary>Returns every role together with its permission grants and holder count.</summary>
    [HttpGet]
    [RequiresPermission("roles.view", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoleDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListRoles() =>
        (await _mediator.Send(new ListRolesQuery())).ToActionResult();

    /// <summary>Returns the people who currently hold a role — the list behind its holder count.</summary>
    [HttpGet("{roleId:guid}/holders")]
    [RequiresPermission("roles.view", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoleHolderDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListRoleHolders(Guid roleId) =>
        (await _mediator.Send(new ListRoleHoldersQuery(roleId))).ToActionResult();

    /// <summary>Every permission that exists, with the scopes it allows and each scope's tier — what the role
    /// editor offers, including permissions a role does not hold yet.</summary>
    [HttpGet("permission-catalog")]
    [RequiresPermission("roles.view", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PermissionCatalogEntryDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListPermissionCatalog() =>
        (await _mediator.Send(new ListPermissionCatalogQuery())).ToActionResult();

    public record CreateRoleRequest(string Name, string? Description, bool AssignableByDepartmentHeads = false);
    public record CloneRoleRequest(string NewName);
    public record UpdateRoleRequest(string Name, string? Description);

    /// <summary>Creates a role with no permissions.</summary>
    [HttpPost]
    [RequiresPermission("roles.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request) =>
        (await _mediator.Send(new CreateRoleCommand(
            request.Name, request.Description, request.AssignableByDepartmentHeads, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Creates a role with the same permissions as an existing one.</summary>
    [HttpPost("{roleId:guid}/clone")]
    [RequiresPermission("roles.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CloneRole(Guid roleId, [FromBody] CloneRoleRequest request) =>
        (await _mediator.Send(new CloneRoleCommand(roleId, request.NewName, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Renames a role or changes its description.</summary>
    [HttpPatch("{roleId:guid}")]
    [RequiresPermission("roles.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateRole(Guid roleId, [FromBody] UpdateRoleRequest request) =>
        (await _mediator.Send(new UpdateRoleCommand(roleId, request.Name, request.Description, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Deactivates a role, removing its access from everyone who holds it.</summary>
    [HttpPost("{roleId:guid}/deactivate")]
    [RequiresPermission("roles.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeactivateRole(Guid roleId) =>
        (await _mediator.Send(new DeactivateRoleCommand(roleId, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Reactivates a deactivated role.</summary>
    [HttpPost("{roleId:guid}/reactivate")]
    [RequiresPermission("roles.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReactivateRole(Guid roleId) =>
        (await _mediator.Send(new ReactivateRoleCommand(roleId, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Puts a starter role's permissions back to their original definition.</summary>
    [HttpPost("{roleId:guid}/reset")]
    [RequiresPermission("roles.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResetRole(Guid roleId) =>
        (await _mediator.Send(new ResetRoleCommand(roleId, GetActorId(), GetIp()))).ToActionResult();

    private Guid GetActorId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? GetIp() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
