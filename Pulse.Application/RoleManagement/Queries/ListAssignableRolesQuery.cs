using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Users;
using Pulse.Domain.Engineers;
using MediatR;

namespace Pulse.Application.RoleManagement.Queries;

/// <summary>The roles the caller may give one person, by the same rules GiveRoleCommand enforces, so the
/// screen never offers a role that the save would refuse. Empty when the caller may give them none.</summary>
public record ListAssignableRolesQuery(Guid TargetEngineerId, Guid ActorId, string ActorRole)
    : IRequest<ServiceResult<IReadOnlyList<string>>>;

public class ListAssignableRolesHandler
    : IRequestHandler<ListAssignableRolesQuery, ServiceResult<IReadOnlyList<string>>>
{
    private readonly IEngineerRepository _engineers;
    private readonly ITeamRepository _teams;
    private readonly IRoleAccessResolver _roleAccess;

    public ListAssignableRolesHandler(IEngineerRepository engineers, ITeamRepository teams, IRoleAccessResolver roleAccess)
    {
        _engineers = engineers;
        _teams = teams;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<IReadOnlyList<string>>> Handle(ListAssignableRolesQuery query, CancellationToken ct)
    {
        var engineer = await _engineers.GetByIdAsync(query.TargetEngineerId, ct);
        if (engineer is null)
            return ServiceResult<IReadOnlyList<string>>.Fail("NOT_FOUND", $"User '{query.TargetEngineerId}' not found.");

        // RB-09: nobody can change a role they hold.
        if (engineer.Id == query.ActorId)
            return None();

        var (scope, scopeProblem) = await UserManagementScope.ResolveDepartmentAsync(
            query.ActorId, query.ActorRole, _engineers, _teams, _roleAccess, ct, "roles.assign");
        if (scopeProblem is not null)
            return None();

        IEnumerable<string> roles = Roles.All;
        if (!scope!.IsUnrestricted)
        {
            if (await UserManagementScope.CheckTargetAsync(scope, engineer, _teams, ct) is not null)
                return None();
            roles = Roles.CreatableByDeptHead(query.ActorRole);
        }

        var held = await _roleAccess.GetActiveRoleNamesAsync(engineer.Id, ct);
        return ServiceResult<IReadOnlyList<string>>.Ok(roles.Where(r => !held.Contains(r)).ToList());
    }

    private static ServiceResult<IReadOnlyList<string>> None() => ServiceResult<IReadOnlyList<string>>.Ok([]);
}
