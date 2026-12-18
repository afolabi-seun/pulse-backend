using Pulse.Application.Auth;
using FluentAssertions;

namespace Pulse.UnitTests.Auth;

/// <summary>
/// RoleCatalogSeed is a bulk-generated snapshot of Cadence's own role_permissions table (not
/// hand-typed), so what it actually needs proving is internal consistency against PermissionCatalog
/// — not that each of its 612 grants is individually correct (that already happened on the Cadence
/// side, across many RBAC/Directives sessions).
/// </summary>
public class RoleCatalogSeedTests
{
    [Fact]
    public void Has_exactly_the_starter_role_count_this_was_generated_from()
    {
        // A change here is a deliberate re-sync with Cadence's own role_permissions table, not an
        // accident — bump this with the edit.
        RoleCatalogSeed.Roles.Should().HaveCount(17);
    }

    [Fact]
    public void No_role_name_is_duplicated()
    {
        RoleCatalogSeed.Roles.Select(r => r.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Every_role_has_a_non_empty_name_and_description()
    {
        RoleCatalogSeed.Roles.Should().OnlyContain(r => !string.IsNullOrWhiteSpace(r.Name));
        RoleCatalogSeed.Roles.Should().OnlyContain(r => !string.IsNullOrWhiteSpace(r.Description));
    }

    [Fact]
    public void No_role_grants_the_same_permission_key_twice()
    {
        RoleCatalogSeed.Roles.Should().OnlyContain(r =>
            r.Grants.Select(g => g.PermissionKey).Distinct().Count() == r.Grants.Count);
    }

    [Fact]
    public void Every_grant_references_a_real_catalog_permission_at_a_scope_it_actually_allows()
    {
        foreach (var role in RoleCatalogSeed.Roles)
        foreach (var grant in role.Grants)
        {
            PermissionCatalog.All.Should().ContainKey(grant.PermissionKey,
                $"role '{role.Name}' grants '{grant.PermissionKey}', which must be a real catalog permission");
            PermissionCatalog.All[grant.PermissionKey].AllowedScopes.Should().Contain(grant.Scope,
                $"role '{role.Name}' grants '{grant.PermissionKey}' at {grant.Scope}, which the catalog must allow for that key");
        }
    }
}
