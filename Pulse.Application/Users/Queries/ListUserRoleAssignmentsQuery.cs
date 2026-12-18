using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.Users.Queries;

/// <summary>RB-04/RB-05: one of a user's currently-held roles, for the "Roles held" list — its end
/// date (null means no expiry) and who assigned it, so the Users admin page can show and remove each
/// one individually instead of the single-role picker it used to be.</summary>
public record RoleAssignmentDto(string Role, string? RoleDescription, DateOnly? EndDate, string? AssignedByName, DateTime AssignedAt);

public record ListUserRoleAssignmentsQuery(Guid UserId) : IRequest<ServiceResult<IReadOnlyList<RoleAssignmentDto>>>;

public class ListUserRoleAssignmentsHandler : IRequestHandler<ListUserRoleAssignmentsQuery, ServiceResult<IReadOnlyList<RoleAssignmentDto>>>
{
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAssignmentSync _roleAssignments;

    public ListUserRoleAssignmentsHandler(IEngineerRepository engineers, IRoleAssignmentSync roleAssignments)
    {
        _engineers = engineers;
        _roleAssignments = roleAssignments;
    }

    public async Task<ServiceResult<IReadOnlyList<RoleAssignmentDto>>> Handle(ListUserRoleAssignmentsQuery query, CancellationToken ct)
    {
        var engineer = await _engineers.GetByIdAsync(query.UserId, ct);
        if (engineer is null)
            return ServiceResult<IReadOnlyList<RoleAssignmentDto>>.Fail("NOT_FOUND", $"User '{query.UserId}' not found.");

        var active = await _roleAssignments.ListActiveAsync(query.UserId, ct);

        var assignerIds = active.Where(a => a.AssignedById is not null).Select(a => a.AssignedById!.Value).Distinct().ToList();
        var assignerNames = assignerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await _engineers.GetByIdsAsync(assignerIds, ct)).ToDictionary(e => e.Id, e => e.Name);

        var dtos = active
            .Select(a => new RoleAssignmentDto(
                a.RoleName, a.RoleDescription, a.EndDate,
                a.AssignedById is Guid assignerId ? assignerNames.GetValueOrDefault(assignerId) : null,
                a.CreatedAt))
            .ToList();

        return ServiceResult<IReadOnlyList<RoleAssignmentDto>>.Ok(dtos);
    }
}
