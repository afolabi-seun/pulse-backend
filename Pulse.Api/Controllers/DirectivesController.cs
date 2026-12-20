using System.Security.Claims;
using Asp.Versioning;
using Pulse.Api.Attributes;
using Pulse.Api.Authorization;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.Directives;
using Pulse.Application.Directives.Commands;
using Pulse.Application.Directives.Queries;
using Pulse.Domain.Directives;
using Pulse.Domain.Permissions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

/// <summary>Directives v2 spec (sources/Pulse Requirements Executive C and Directives v2.docx),
/// Phase B: the Directive entity and its core status workflow. Create/AssignToDepartments are
/// gated by a fixed [RequiresPermission] (directives.create/assign_department are Organisation-only
/// — Leadership, Operating Executive). Every other action is data-driven — see DirectivePolicy — not
/// a fixed role list, same deliberate omission as TasksController's PR-approval actions; reads
/// (List/Get) are gated purely by whatever scope the actor's role resolves to for directives.view,
/// same no-fixed-floor shape as SprintsController.GetSprint/WikiController.GetWikiPage.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/directives")]
[Tags("Directives")]
[EngineerAuth]
public class DirectivesController : ControllerBase
{
    private readonly IMediator _mediator;

    public DirectivesController(IMediator mediator) => _mediator = mediator;

    public record CreateDirectiveRequest(string Title, string? Description, string? SuccessCriteria, Guid AssigneeEngineerId, DateOnly DueDate, string Priority);
    public record AssignDirectiveToDepartmentsRequest(string Title, string? Description, string? SuccessCriteria, IReadOnlyList<Guid> DepartmentIds, DateOnly DueDate, string Priority);
    public record EditDirectiveRequest(string Title, string? Description, string? SuccessCriteria, DateOnly DueDate, string Priority);
    public record ReassignDirectiveRequest(Guid? NewAssigneeEngineerId, Guid? NewDepartmentId);
    public record RequestClarificationRequest(string Note);
    public record AnswerClarificationRequest(string Answer);

    /// <summary>DR-07: directives visible to the caller, optionally filtered.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DirectiveDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListDirectives([FromQuery] DirectiveStatus? status, [FromQuery] Guid? departmentId, [FromQuery] bool? overdue) =>
        (await _mediator.Send(new ListDirectivesQuery(GetActorId(), status, departmentId, overdue))).ToActionResult();

    /// <summary>The people a directive can be assigned to.</summary>
    [HttpGet("assignees")]
    [RequiresPermission("directives.create", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DirectiveAssigneeDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListAssignees() =>
        (await _mediator.Send(new ListDirectiveAssigneesQuery())).ToActionResult();

    [HttpGet("{id:guid}", Name = "GetDirective")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDetailDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetDirective(Guid id) =>
        (await _mediator.Send(new GetDirectiveQuery(id, GetActorId()))).ToActionResult();

    /// <summary>DR-01: assigns a directive to another Leadership member or the Operating Executive.</summary>
    [HttpPost]
    [RequiresPermission("directives.create", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateDirective([FromBody] CreateDirectiveRequest request)
    {
        if (!Enum.TryParse<DirectivePriority>(request.Priority, ignoreCase: true, out var priority))
            return ServiceResult<DirectiveDto>.Fail("VALIDATION_ERROR", $"Unknown priority '{request.Priority}'.").ToActionResult();

        var result = await _mediator.Send(new CreateDirectiveCommand(
            request.Title, request.Description, request.SuccessCriteria, request.AssigneeEngineerId, request.DueDate, priority, GetActorId(), GetIp()));
        return result.ToCreatedResult("GetDirective", new { id = result.Data?.Id });
    }

    /// <summary>DR-02: the Operating Executive assigns a directive to one or more departments —
    /// one copy per department, grouped by a shared batch id.</summary>
    [HttpPost("departments")]
    [RequiresPermission("directives.assign_department", Scope.Organisation)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DirectiveDto>>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignDirectiveToDepartments([FromBody] AssignDirectiveToDepartmentsRequest request)
    {
        if (!Enum.TryParse<DirectivePriority>(request.Priority, ignoreCase: true, out var priority))
            return ServiceResult<IReadOnlyList<DirectiveDto>>.Fail("VALIDATION_ERROR", $"Unknown priority '{request.Priority}'.").ToActionResult();

        return (await _mediator.Send(new AssignDirectiveToDepartmentsCommand(
            request.Title, request.Description, request.SuccessCriteria, request.DepartmentIds, request.DueDate, priority, GetActorId(), GetIp()))).ToCreatedResult();
    }

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPatch("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> EditDirective(Guid id, [FromBody] EditDirectiveRequest request)
    {
        if (!Enum.TryParse<DirectivePriority>(request.Priority, ignoreCase: true, out var priority))
            return ServiceResult<DirectiveDto>.Fail("VALIDATION_ERROR", $"Unknown priority '{request.Priority}'.").ToActionResult();

        return (await _mediator.Send(new EditDirectiveCommand(
            id, request.Title, request.Description, request.SuccessCriteria, request.DueDate, priority, GetActorId(), GetIp()))).ToActionResult();
    }

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/reassign")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReassignDirective(Guid id, [FromBody] ReassignDirectiveRequest request) =>
        (await _mediator.Send(new ReassignDirectiveCommand(id, request.NewAssigneeEngineerId, request.NewDepartmentId, GetActorId(), GetIp()))).ToActionResult();

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelDirective(Guid id) =>
        (await _mediator.Send(new CancelDirectiveCommand(id, GetActorId(), GetIp()))).ToActionResult();

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/accept")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AcceptDirective(Guid id) =>
        (await _mediator.Send(new AcceptDirectiveCommand(id, GetActorId(), GetIp()))).ToActionResult();

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/request-clarification")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RequestClarification(Guid id, [FromBody] RequestClarificationRequest request) =>
        (await _mediator.Send(new RequestDirectiveClarificationCommand(id, request.Note, GetActorId(), GetIp()))).ToActionResult();

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/answer-clarification")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AnswerClarification(Guid id, [FromBody] AnswerClarificationRequest request) =>
        (await _mediator.Send(new AnswerDirectiveClarificationCommand(id, request.Answer, GetActorId(), GetIp()))).ToActionResult();

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/start")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkInProgress(Guid id) =>
        (await _mediator.Send(new MarkDirectiveInProgressCommand(id, GetActorId(), GetIp()))).ToActionResult();

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/done")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkDone(Guid id) =>
        (await _mediator.Send(new MarkDirectiveDoneCommand(id, GetActorId(), GetIp()))).ToActionResult();

    /// <remarks>Authorization is data-driven — see DirectivePolicy — not a fixed role list.</remarks>
    [HttpPost("{id:guid}/reopen")]
    [ProducesResponseType(typeof(ApiResponse<DirectiveDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Reopen(Guid id) =>
        (await _mediator.Send(new ReopenDirectiveCommand(id, GetActorId(), GetIp()))).ToActionResult();

    private Guid GetActorId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? GetIp() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
