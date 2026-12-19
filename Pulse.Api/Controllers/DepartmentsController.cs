using System.Security.Claims;
using Asp.Versioning;
using Pulse.Api.Attributes;
using Pulse.Api.Authorization;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.Departments;
using Pulse.Application.Departments.Commands;
using Pulse.Application.Departments.Queries;
using Pulse.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

/// <summary>Create/edit real department records and set their head - Protected tier, Organisation
/// scope only (no department-head self-service here). Team.Department remains the live free-text
/// field every existing permission check reads; these records are additive groundwork (RBAC port of
/// Cadence's DepartmentsController), not yet the source of truth anywhere else in the app.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/departments")]
[Tags("Departments")]
[EngineerAuth]
public class DepartmentsController : ControllerBase
{
    private readonly IMediator _mediator;

    public DepartmentsController(IMediator mediator) => _mediator = mediator;

    public record CreateDepartmentRequest(string Name, Guid? HeadId);
    public record UpdateDepartmentRequest(string? Name, Guid? HeadId, bool? ClearHead, bool? Deactivate);

    /// <summary>Returns every department. Anyone who can see directives needs the list too, to assign
    /// and filter them.</summary>
    [HttpGet]
    [RequiresPermission("departments.manage", Scope.Organisation, OrPermissionKey = "directives.view", OrMinimumScope = Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DepartmentDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListDepartments() =>
        (await _mediator.Send(new ListDepartmentsQuery())).ToActionResult();

    /// <summary>Returns a single department by ID.</summary>
    [HttpGet("{id:guid}", Name = "GetDepartment")]
    [RequiresPermission("departments.manage", Scope.Organisation, OrPermissionKey = "directives.view", OrMinimumScope = Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<DepartmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetDepartment(Guid id) =>
        (await _mediator.Send(new GetDepartmentQuery(id))).ToActionResult();

    /// <summary>Creates a new department, optionally setting its head.</summary>
    [HttpPost]
    [RequiresPermission("departments.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<DepartmentDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateDepartment([FromBody] CreateDepartmentRequest request)
    {
        var result = await _mediator.Send(new CreateDepartmentCommand(request.Name, request.HeadId, GetActorId(), GetIp()));
        return result.ToCreatedResult("GetDepartment", new { id = result.Data?.Id });
    }

    /// <summary>Renames a department and/or sets or clears its head.</summary>
    [HttpPatch("{id:guid}")]
    [RequiresPermission("departments.manage", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<DepartmentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateDepartment(Guid id, [FromBody] UpdateDepartmentRequest request) =>
        (await _mediator.Send(new UpdateDepartmentCommand(
            id, request.Name, request.HeadId, request.ClearHead, request.Deactivate, GetActorId(), GetIp()))).ToActionResult();

    private Guid GetActorId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? GetIp() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
