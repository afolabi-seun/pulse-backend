using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.RoleManagement.Queries;

public record RoleHolderDto(Guid Id, string Name, string Email);

public record ListRoleHoldersQuery(Guid RoleId) : IRequest<ServiceResult<IReadOnlyList<RoleHolderDto>>>;

public class ListRoleHoldersHandler : IRequestHandler<ListRoleHoldersQuery, ServiceResult<IReadOnlyList<RoleHolderDto>>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;

    public ListRoleHoldersHandler(IRoleRepository roles, IEngineerRepository engineers)
    {
        _roles = roles;
        _engineers = engineers;
    }

    public async Task<ServiceResult<IReadOnlyList<RoleHolderDto>>> Handle(ListRoleHoldersQuery query, CancellationToken ct)
    {
        // Another organization's role is filtered out by the repository, so it reads as not found.
        var role = await _roles.GetByIdAsync(query.RoleId, ct);
        if (role is null)
            return ServiceResult<IReadOnlyList<RoleHolderDto>>.Fail("NOT_FOUND", $"Role '{query.RoleId}' not found.");

        // The same lookup ListRolesHandler counts with, so the list always matches the number shown.
        var holders = (await _engineers.ListByRoleAsync(role.Name, ct))
            .OrderBy(e => e.Name)
            .Select(e => new RoleHolderDto(e.Id, e.Name, e.Email))
            .ToList();

        return ServiceResult<IReadOnlyList<RoleHolderDto>>.Ok(holders);
    }
}
