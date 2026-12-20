using System.Security.Claims;
using Asp.Versioning;
using Pulse.Api.Authorization;
using Pulse.Application.Auth;
using Pulse.Api.Common;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.RoleManagement.Commands;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Application.Users;
using Pulse.Application.Users.Commands;
using Pulse.Application.Users.Queries;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using Pulse.Domain.Tasks;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Pulse.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/users")]
[Tags("Users")]
public class UsersController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly IRoleAccessResolver _roleAccess;

    public UsersController(IMediator mediator, IRoleAccessResolver roleAccess)
    {
        _mediator = mediator;
        _roleAccess = roleAccess;
    }

    public record CreateUserRequest(string Name, string Email, string Role, int BaselinePoints, int BaselineCycleDays, Guid? TeamId, bool IsQa = false, string? Discipline = null);
    public record UpdateUserRequest(bool? IsActive, bool? UnlockAccount, Guid? TeamId, bool? IsQa = null, string? Discipline = null);
    public record GiveRoleRequest(string Role, DateOnly? EndDate);

    /// <summary>Returns all users including inactive accounts, ordered by name.</summary>
    [HttpGet]
    [RequiresCapability(CapabilityRegistry.PmOrAbove, CapabilityRegistry.ExecutiveRead, CapabilityRegistry.HrRead)]
    [ProducesResponseType(typeof(ApiResponse<PagedResultDto<UserDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListUsers(
        [FromQuery] int limit = 25,
        [FromQuery] string? cursor = null,
        [FromQuery] string? role = null,
        [FromQuery] string? team = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] bool? isQa = null)
    {
        var callerRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var callerId   = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return (await _mediator.Send(new ListUsersQuery(limit, cursor, callerRole, callerId, role, team, isActive, isQa))).ToActionResult();
    }

    /// <summary>Creates a new user account and sends an activation email.</summary>
    /// <remarks>
    /// Roles.UserManagementGlobalRoles (Head of PMO, Project Manager, Head of Product) can create
    /// any role. Other department heads can only create roles within their own department and
    /// cannot create head-level roles.
    /// A cryptographically random temporary password is assigned. The user must set their own
    /// password via the activation link (valid 24 hours) before they can log in.
    /// </remarks>
    [HttpPost]
    [RequiresPermission("users.manage", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<UserDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request)
    {
        var callerRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var (isOrgWide, problem) = await UserManagementScope.ResolveAsync(GetActorId(), _roleAccess, HttpContext.RequestAborted);
        if (problem is not null)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Failure(problem.Code, problem.Message));

        if (isOrgWide != true)
        {
            var allowed = Roles.CreatableByDeptHead(callerRole);
            if (!allowed.Contains(request.Role))
                return StatusCode(StatusCodes.Status403Forbidden,
                    ApiResponse<object>.Failure("FORBIDDEN",
                        "You can only create users with roles in your department."));
        }

        Discipline? discipline = request.Discipline is not null && Enum.TryParse<Discipline>(request.Discipline, ignoreCase: true, out var parsedDisc)
            ? parsedDisc : null;

        var result = await _mediator.Send(new CreateUserCommand(
            request.Name, request.Email, request.Role,
            request.BaselinePoints, request.BaselineCycleDays,
            request.TeamId, request.IsQa, discipline, GetActorId(), callerRole, GetIp()));

        return result.ToCreatedResult("GetUser", new { id = result.Data?.Id });
    }

    public record CheckEmailsRequest(IReadOnlyList<string> Emails);

    /// <summary>Checks which of the given emails already have an account. For vetting a batch of
    /// candidate invitees without needing direct database access.</summary>
    [HttpPost("check-emails")]
    [RequiresPermission("users.manage", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<EmailExistsDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CheckEmails([FromBody] CheckEmailsRequest request) =>
        (await _mediator.Send(new CheckEmailsExistQuery(request.Emails))).ToActionResult();

    /// <summary>Returns a single user by ID.</summary>
    [HttpGet("{id:guid}", Name = "GetUser")]
    [RequiresCapability(CapabilityRegistry.PmOrAbove, CapabilityRegistry.ExecutiveRead, CapabilityRegistry.HrRead)]
    [ProducesResponseType(typeof(ApiResponse<UserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetUser(Guid id) =>
        (await _mediator.Send(new GetUserQuery(id))).ToActionResult();

    /// <summary>Partially updates a user — active status, team, QA flag/discipline, or account unlock.
    /// Role changes go through the dedicated roles endpoints below (RB-04: a person can hold several
    /// at once, so "update the role" no longer means anything here).</summary>
    [HttpPatch("{id:guid}")]
    [RequiresPermission("users.manage", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<UserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateUser(Guid id, [FromBody] UpdateUserRequest request)
    {
        Discipline? discipline = request.Discipline is not null && Enum.TryParse<Discipline>(request.Discipline, ignoreCase: true, out var parsedDisc)
            ? parsedDisc : null;

        return (await _mediator.Send(new UpdateUserCommand(
            id, request.IsActive, request.UnlockAccount, request.TeamId,
            request.IsQa, discipline, GetActorId(), User.FindFirstValue(ClaimTypes.Role) ?? string.Empty, GetIp()))).ToActionResult();
    }

    /// <summary>Returns the roles a user currently holds — RB-04, a person can hold several at once —
    /// each with its end date (if any, RB-05) and who assigned it.</summary>
    [HttpGet("{id:guid}/roles")]
    [RequiresPermission("users.view", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<RoleAssignmentDto>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListRoles(Guid id) =>
        (await _mediator.Send(new ListUserRoleAssignmentsQuery(id))).ToActionResult();

    /// <summary>Gives a user an additional role, alongside any they already hold, optionally ending on
    /// a given date.</summary>
    /// <remarks>
    /// Non-org-wide actors can only give their department's roles, only to people in their own department, and only to someone who isn't themselves.
    /// </remarks>
    [HttpPost("{id:guid}/roles")]
    [RequiresPermission("roles.assign", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<UserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GiveRole(Guid id, [FromBody] GiveRoleRequest request) =>
        (await _mediator.Send(new GiveRoleCommand(
            id, request.Role, request.EndDate, GetActorId(), User.FindFirstValue(ClaimTypes.Role) ?? string.Empty, GetIp()))).ToActionResult();

    /// <summary>Removes one of a user's roles, leaving any other they hold untouched. Refused if it's
    /// their only one.</summary>
    [HttpDelete("{id:guid}/roles/{role}")]
    [RequiresPermission("roles.assign", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<UserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RemoveRole(Guid id, string role) =>
        (await _mediator.Send(new RemoveRoleCommand(
            id, role, GetActorId(), User.FindFirstValue(ClaimTypes.Role) ?? string.Empty, GetIp()))).ToActionResult();

    /// <summary>Whether the caller may edit, deactivate or re-invite this user.</summary>
    [HttpGet("{id:guid}/can-manage")]
    [RequiresPermission("users.manage", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CanManage(Guid id) =>
        (await _mediator.Send(new CanManageUserQuery(
            id, GetActorId(), User.FindFirstValue(ClaimTypes.Role) ?? string.Empty))).ToActionResult();

    /// <summary>The roles the caller may give this user. Empty when they may give none.</summary>
    [HttpGet("{id:guid}/assignable-roles")]
    [RequiresPermission("roles.assign", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<string>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAssignableRoles(Guid id) =>
        (await _mediator.Send(new ListAssignableRolesQuery(
            id, GetActorId(), User.FindFirstValue(ClaimTypes.Role) ?? string.Empty))).ToActionResult();

    /// <summary>The caller's own role requests for this user that are still waiting for approval.</summary>
    [HttpGet("{id:guid}/role-requests")]
    [RequiresPermission("roles.assign", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MyRoleAssignmentRequestDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListMyRoleRequests(Guid id) =>
        (await _mediator.Send(new ListMyRoleAssignmentRequestsQuery(id, GetActorId()))).ToActionResult();

    /// <summary>Withdraws a role request. Only the person who made it may.</summary>
    [HttpDelete("{id:guid}/role-requests/{requestId:guid}")]
    [RequiresPermission("roles.assign", Scope.Department)]
    [ProducesResponseType(typeof(ApiResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> WithdrawRoleRequest(Guid id, Guid requestId) =>
        (await _mediator.Send(new CancelRoleAssignmentCommand(id, requestId, GetActorId(), GetIp()))).ToActionResult();

    /// <summary>Resends the account activation email to a user with a fresh link.</summary>
    [HttpPost("{id:guid}/resend-invite")]
    [RequiresPermission("users.manage", Scope.Department)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ResendInvite(Guid id)
    {
        var result = await _mediator.Send(new ResendInviteCommand(id, GetActorId(), User.FindFirstValue(ClaimTypes.Role) ?? string.Empty, GetIp()));
        return result.IsSuccess ? NoContent() : result.ToActionResult();
    }

    /// <summary>Soft-deletes a user by deactivating their account. All historical data is preserved.</summary>
    /// <remarks>
    /// Roles.UserManagementGlobalRoles (Head of PMO, Project Manager, Head of Product) can
    /// deactivate any user. Other department heads can only deactivate users whose role falls
    /// within their own department.
    /// </remarks>
    [HttpDelete("{id:guid}")]
    [RequiresPermission("users.manage", Scope.Department)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> DeleteUser(Guid id)
    {
        var callerRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var result = await _mediator.Send(new DeleteUserCommand(id, GetActorId(), callerRole, GetIp()));
        return result.IsSuccess ? NoContent() : result.ToActionResult();
    }

    private Guid GetActorId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? GetIp() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
