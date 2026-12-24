using Pulse.Application.Auth;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.RoleManagement;
using MediatR;

namespace Pulse.Application.RoleManagement.Queries;

/// <summary>The Approvals screen's third list: sensitive permissions waiting to be given to a role.</summary>
public record PendingGrantRequestDto(
    Guid Id, Guid RoleId, string RoleName, string PermissionKey, string PermissionDescription,
    string Area, string Scope, Guid RequestedById, string RequestedByName, DateTime ExpiresAt)
{
    public static PendingGrantRequestDto From(PermissionGrantRequest request, string roleName, string requestedByName)
    {
        var (description, area) = PermissionCatalog.All.TryGetValue(request.PermissionKey, out var permission)
            ? (permission.Description, permission.Area)
            : (request.PermissionKey, "Uncatalogued");
        return new(request.Id, request.RoleId, roleName, request.PermissionKey, description, area,
            request.Scope.ToString(), request.RequestedById, requestedByName, request.ExpiresAt);
    }
}

public record ListPendingGrantRequestsQuery : IRequest<ServiceResult<IReadOnlyList<PendingGrantRequestDto>>>;

public class ListPendingGrantRequestsHandler : IRequestHandler<ListPendingGrantRequestsQuery, ServiceResult<IReadOnlyList<PendingGrantRequestDto>>>
{
    private readonly IPermissionGrantRequestRepository _requests;
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;

    public ListPendingGrantRequestsHandler(IPermissionGrantRequestRepository requests, IRoleRepository roles, IEngineerRepository engineers)
    {
        _requests = requests;
        _roles = roles;
        _engineers = engineers;
    }

    public async Task<ServiceResult<IReadOnlyList<PendingGrantRequestDto>>> Handle(ListPendingGrantRequestsQuery query, CancellationToken ct)
    {
        var dtos = new List<PendingGrantRequestDto>();
        foreach (var request in await _requests.ListPendingAsync(ct))
        {
            var role = await _roles.GetByIdAsync(request.RoleId, ct);
            var requester = await _engineers.GetByIdAsync(request.RequestedById, ct);
            dtos.Add(PendingGrantRequestDto.From(request, role?.Name ?? "Unknown role", requester?.Name ?? "Unknown"));
        }
        return ServiceResult<IReadOnlyList<PendingGrantRequestDto>>.Ok(dtos);
    }
}
