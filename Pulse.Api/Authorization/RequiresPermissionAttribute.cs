using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.Api.Authorization;

/// <summary>
/// RBAC port (RB-19, "[RequiresPermission] replaces [RequiresCapability]; no endpoint is left
/// without one") — the generic filter target. Checks the caller's REAL, per-engineer RoleAssignment
/// data (<see cref="IRoleAccessResolver.ResolveAsync(Guid, CancellationToken)"/>) for permissionKey at
/// minimumScope or wider — not the bare role claim; IRoleAssignmentSync keeps every engineer's
/// assignment in step with their Engineer.Role, so this always reflects "today's access." Tenancy
/// needs no special handling here: the resolver's own queries are already org-scoped by the engineer's
/// real RoleAssignment rows, which IRoleAssignmentSync resolves within the engineer's own
/// organization at assignment time.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequiresPermissionAttribute : Attribute, IAsyncAuthorizationFilter
{
    private readonly string _permissionKey;
    private readonly Scope _minimumScope;

    /// <summary>A second permission that also grants access, for a read that two different jobs need.</summary>
    public string? OrPermissionKey { get; init; }

    /// <summary>The minimum scope for <see cref="OrPermissionKey"/>.</summary>
    public Scope OrMinimumScope { get; init; }

    public RequiresPermissionAttribute(string permissionKey, Scope minimumScope)
    {
        _permissionKey = permissionKey;
        _minimumScope = minimumScope;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;

        if (!user.Identity?.IsAuthenticated ?? true)
        {
            context.Result = new UnauthorizedObjectResult(
                ApiResponse<object>.Failure("UNAUTHORIZED", "Authentication required."));
            return;
        }

        var engineerIdClaim = user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var resolver = context.HttpContext.RequestServices.GetRequiredService<IRoleAccessResolver>();
        var resolved = Guid.TryParse(engineerIdClaim, out var engineerId)
            ? await resolver.ResolveAsync(engineerId, context.HttpContext.RequestAborted)
            : null;

        bool Holds(string key, Scope minimum) => resolved is not null && resolved.TryGetValue(key, out var granted) && granted >= minimum;

        if (!Holds(_permissionKey, _minimumScope) && !(OrPermissionKey is not null && Holds(OrPermissionKey, OrMinimumScope)))
        {
            context.Result = new ObjectResult(
                ApiResponse<object>.Failure("FORBIDDEN", $"'{_permissionKey}' at {_minimumScope} scope or wider is required."))
            { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}
