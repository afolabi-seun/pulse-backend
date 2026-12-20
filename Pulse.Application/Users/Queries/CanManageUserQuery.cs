using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.Users.Queries;

/// <summary>May the caller edit, deactivate or re-invite this person? The same rules the save enforces, so the
/// screen never offers an action that would be refused.</summary>
public record CanManageUserQuery(Guid TargetEngineerId, Guid ActorId, string ActorRole) : IRequest<ServiceResult<bool>>;

public class CanManageUserHandler : IRequestHandler<CanManageUserQuery, ServiceResult<bool>>
{
    private readonly IEngineerRepository _engineers;
    private readonly ITeamRepository _teams;
    private readonly IRoleAccessResolver _roleAccess;

    public CanManageUserHandler(IEngineerRepository engineers, ITeamRepository teams, IRoleAccessResolver roleAccess)
    {
        _engineers = engineers;
        _teams = teams;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<bool>> Handle(CanManageUserQuery query, CancellationToken ct)
    {
        var engineer = await _engineers.GetByIdAsync(query.TargetEngineerId, ct);
        if (engineer is null)
            return ServiceResult<bool>.Fail("NOT_FOUND", $"User '{query.TargetEngineerId}' not found.");

        // Nobody deactivates or re-invites themselves.
        if (engineer.Id == query.ActorId)
            return ServiceResult<bool>.Ok(false);

        var (scope, scopeProblem) = await UserManagementScope.ResolveDepartmentAsync(
            query.ActorId, query.ActorRole, _engineers, _teams, _roleAccess, ct);
        if (scopeProblem is not null)
            return ServiceResult<bool>.Ok(false);

        return ServiceResult<bool>.Ok(await UserManagementScope.CheckTargetAsync(scope!, engineer, _teams, ct) is null);
    }
}
