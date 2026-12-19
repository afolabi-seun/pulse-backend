using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Directives;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Directives.Queries;

/// <summary>DR-07: the assigner (always Organisation-scoped — Leadership, Operating Executive) sees
/// every directive they assigned, filterable by status, department and overdue; a department head
/// (Department scope) sees only the directives routed to a department they head. No fixed
/// [RequiresPermission] floor — same reachability-by-resolved-scope shape as GetDirectiveQuery.</summary>
public record ListDirectivesQuery(
    Guid ActorId, DirectiveStatus? Status, Guid? DepartmentId, bool? Overdue) : IRequest<ServiceResult<IReadOnlyList<DirectiveDto>>>;

public class ListDirectivesHandler : IRequestHandler<ListDirectivesQuery, ServiceResult<IReadOnlyList<DirectiveDto>>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IEngineerRepository _engineers;
    private readonly IDepartmentRepository _departments;
    private readonly IRoleAccessResolver _roleAccess;

    public ListDirectivesHandler(
        IDirectiveRepository directives, IEngineerRepository engineers, IDepartmentRepository departments, IRoleAccessResolver roleAccess)
    {
        _directives = directives;
        _engineers = engineers;
        _departments = departments;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<IReadOnlyList<DirectiveDto>>> Handle(ListDirectivesQuery query, CancellationToken ct)
    {
        var resolved = await _roleAccess.ResolveAsync(query.ActorId, ct);
        if (!resolved.TryGetValue("directives.view", out var scope))
            return ServiceResult<IReadOnlyList<DirectiveDto>>.Fail("FORBIDDEN", "You do not have access to directives.");

        var all = await _directives.ListAllAsync(ct);
        IEnumerable<Directive> visible = await DirectivePolicy.FilterVisibleAsync(all, query.ActorId, scope, _departments, ct);

        if (query.Status.HasValue)
            visible = visible.Where(d => d.Status == query.Status.Value);
        if (query.DepartmentId.HasValue)
            visible = visible.Where(d => d.AssignedToDepartmentId == query.DepartmentId.Value);
        if (query.Overdue == true)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            visible = visible.Where(d => d.DueDate < today && d.Status is not (DirectiveStatus.Done or DirectiveStatus.Cancelled));
        }

        var ordered = visible.OrderByDescending(d => d.CreatedAt).ToList();
        return ServiceResult<IReadOnlyList<DirectiveDto>>.Ok(await DirectiveNaming.ToDtosAsync(ordered, _engineers, _departments, ct));
    }
}
