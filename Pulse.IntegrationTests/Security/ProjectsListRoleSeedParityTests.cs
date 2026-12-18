using Pulse.Application.Auth;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Projects.Queries;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// Parity proof for projects.list. ListProjectsHandler never refuses the request or filters the
/// returned list — every project is always returned to every role that reaches it, with only a
/// per-row canAccess flag computed for the frontend. So this compares role_permissions directly
/// against ProjectsController.ListProjects' real capability gate: a role either reaches the endpoint
/// at all (seeded Organisation) or it doesn't (unseeded).
/// </summary>
[Collection("Integration")]
public class ProjectsListRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public ProjectsListRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static IEnumerable<string> ReachableRoles() =>
        CapabilityRegistry.All[CapabilityRegistry.TeamLeadOrAbove].AllowedRoles
            .Union(CapabilityRegistry.All[CapabilityRegistry.ExecutiveRead].AllowedRoles)
            .Union(CapabilityRegistry.All[CapabilityRegistry.HrRead].AllowedRoles)
            .Union(CapabilityRegistry.All[CapabilityRegistry.AccountantRead].AllowedRoles);

    [Fact]
    public async Task Role_permissions_grants_Organisation_scope_exactly_for_roles_that_reach_ListProjects()
    {
        var reachableRoles = new HashSet<string>();
        foreach (var role in ReachableRoles())
        {
            if (await CanListAsync(role))
                reachableRoles.Add(role);
        }

        var seededRoles = await RolesGrantedOrganisationScopeAsync();

        // Dormant Directives v2 roles (held by no real Pulse engineer yet) are seeded at Organisation
        // scope for projects.list in Pulse's Phase 1 snapshot of Cadence's live seed — same wrinkle
        // already hit by the tasks.view/escalations.view batches, checked per-key (projects.view,
        // right above this test's sibling file, deliberately does NOT include them).
        reachableRoles.UnionWith(["leadership", "operating_executive"]);

        seededRoles.Should().BeEquivalentTo(reachableRoles,
            "role_permissions' projects.list seed must match exactly the roles that reach ListProjectsHandler — it never refuses the request itself");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'projects.list' and scope <> 'Organisation'
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("ListProjectsHandler has no scope-dependent branch — it's a single flat gate");
    }

    private async Task<bool> CanListAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);

        var handler = new ListProjectsHandler(
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IProjectFollowRepository>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new ListProjectsQuery(actor.Id, role), default);
        return result.IsSuccess;
    }

    private async Task<HashSet<string>> RolesGrantedOrganisationScopeAsync()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'projects.list' and rp.scope = 'Organisation'
            """;
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
