using System.Security.Claims;
using Asp.Versioning;
using Pulse.Api.Attributes;
using Pulse.Api.Authorization;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.RoleManagement;
using Pulse.Application.RoleManagement.Commands;
using Pulse.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

/// <summary>Changing what a role can do. Standard-tier grants apply at once; Protected-tier grants need a
/// different roles.manage holder to approve (the requester cannot approve their own request); Locked-tier
/// grants are refused outright. Taking a permission away is immediate at every tier.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/roles/{roleId:guid}/permission-grants")]
[Tags("Roles")]
[EngineerAuth]
[RequiresPermission("roles.manage", Scope.Organisation)]
public class RolePermissionGrantsController : ControllerBase
{
    private readonly IMediator _mediator;

    public RolePermissionGrantsController(IMediator mediator) => _mediator = mediator;

    public record RequestGrantRequest(string PermissionKey, Scope Scope);
    public record RejectGrantRequest(string? Reason);
    public record UpdatePermissionsRequest(IReadOnlyList<RolePermissionChangeDto> Changes);

    /// <summary>Asks to give the role one permission.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<PermissionGrantOutcomeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RequestGrant(Guid roleId, [FromBody] RequestGrantRequest request) =>
        (await _mediator.Send(new RequestPermissionGrantCommand(roleId, request.PermissionKey, request.Scope, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Approves a pending Protected-tier request. The requester cannot approve their own.</summary>
    [HttpPost("{requestId:guid}/approve")]
    [ProducesResponseType(typeof(ApiResponse<PermissionGrantRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Approve(Guid roleId, Guid requestId) =>
        (await _mediator.Send(new ApprovePermissionGrantCommand(requestId, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Rejects a pending Protected-tier request. The requester cannot reject their own.</summary>
    [HttpPost("{requestId:guid}/reject")]
    [ProducesResponseType(typeof(ApiResponse<PermissionGrantRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Reject(Guid roleId, Guid requestId, [FromBody] RejectGrantRequest request) =>
        (await _mediator.Send(new RejectPermissionGrantCommand(requestId, request.Reason, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Takes a permission away from the role. Immediate at every tier.</summary>
    [HttpDelete("{permissionKey}")]
    [ProducesResponseType(typeof(ApiResponse<RoleDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Revoke(Guid roleId, string permissionKey) =>
        (await _mediator.Send(new RevokePermissionGrantCommand(roleId, permissionKey, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>The role editor's Save: several additions, removals and scope changes at once, all or nothing.</summary>
    [HttpPut]
    [ProducesResponseType(typeof(ApiResponse<UpdateRolePermissionsResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdatePermissions(Guid roleId, [FromBody] UpdatePermissionsRequest request) =>
        (await _mediator.Send(new UpdateRolePermissionsCommand(roleId, request.Changes, GetActorId(), GetIp()))).ToActionResult();

    private Guid GetActorId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? GetIp() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
