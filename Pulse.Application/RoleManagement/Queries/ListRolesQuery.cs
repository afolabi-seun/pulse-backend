using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.RoleManagement.Queries;

public record ListRolesQuery : IRequest<ServiceResult<IReadOnlyList<RoleDto>>>;

public class ListRolesHandler : IRequestHandler<ListRolesQuery, ServiceResult<IReadOnlyList<RoleDto>>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;

    public ListRolesHandler(IRoleRepository roles, IEngineerRepository engineers)
    {
        _roles = roles;
        _engineers = engineers;
    }

    public async Task<ServiceResult<IReadOnlyList<RoleDto>>> Handle(ListRolesQuery query, CancellationToken ct)
    {
        // One holder query per role: an organization has under 20 roles and this isn't a hot path.
        var dtos = new List<RoleDto>();
        foreach (var role in (await _roles.ListAllAsync(ct)).OrderBy(r => r.Name))
            dtos.Add(RoleDto.From(role, (await _engineers.ListByRoleAsync(role.Name, ct)).Count));

        return ServiceResult<IReadOnlyList<RoleDto>>.Ok(dtos);
    }
}
