using Pulse.Application.Auth;
using Pulse.Application.Common;
using MediatR;

namespace Pulse.Application.RoleManagement.Queries;

/// <summary>Every permission that exists, not just a role's current grants — the role editor offers a scope
/// picker for permissions a role does not hold yet. Static data: the permission catalog, reshaped for the wire.</summary>
public record ScopeTierDto(string Scope, string Tier);
public record PermissionCatalogEntryDto(string Key, string Description, string Area, IReadOnlyList<ScopeTierDto> Scopes);

public record ListPermissionCatalogQuery : IRequest<ServiceResult<IReadOnlyList<PermissionCatalogEntryDto>>>;

public class ListPermissionCatalogHandler : IRequestHandler<ListPermissionCatalogQuery, ServiceResult<IReadOnlyList<PermissionCatalogEntryDto>>>
{
    public Task<ServiceResult<IReadOnlyList<PermissionCatalogEntryDto>>> Handle(ListPermissionCatalogQuery query, CancellationToken ct)
    {
        var entries = PermissionCatalog.All.Values
            .OrderBy(p => p.Area).ThenBy(p => p.Key)
            .Select(p => new PermissionCatalogEntryDto(
                p.Key, p.Description, p.Area,
                p.TierByScope.OrderBy(kv => kv.Key).Select(kv => new ScopeTierDto(kv.Key.ToString(), kv.Value.ToString())).ToList()))
            .ToList();
        return Task.FromResult(ServiceResult<IReadOnlyList<PermissionCatalogEntryDto>>.Ok(entries));
    }
}
