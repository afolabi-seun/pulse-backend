using Pulse.Application.Auth;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Escalations;
using Pulse.Application.Overwork;
using Pulse.Application.Reports.Queries;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: reports.view cut over for GetPmoReportHandler. GetPmoReportHandler never
/// refuses the request outright — it SCOPES the data instead — so visibility is proven by whether a
/// project owned by the actor's own team, vs. one owned by a wholly unrelated team, shows up in the
/// returned Projects list. The handler's own-team mechanic is the caller's OWN Engineer.TeamId (not
/// a led team, not department-wide) — the same for every reachable role, heads included; there is
/// no Department branch in the real handler at all, despite the catalog listing one. Both the
/// catalog entry and the full seed already existed in Pulse from the Phase 1 snapshot — no
/// migration needed, only the handler + controller-gate cutover.
///
/// Only TeamLeadOrAbove ∪ ExecutiveRead ∪ HrRead ∪ AccountantRead roles are checked — the
/// controller's real gate for GetPmoReport/GetPmoReportCsv, ported verbatim from Cadence's own
/// parity test.
/// </summary>
[Collection("Integration")]
public class ReportsViewRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public ReportsViewRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static IEnumerable<string> ReachableRoles() =>
        CapabilityRegistry.All[CapabilityRegistry.TeamLeadOrAbove].AllowedRoles
            .Union(CapabilityRegistry.All[CapabilityRegistry.ExecutiveRead].AllowedRoles)
            .Union(CapabilityRegistry.All[CapabilityRegistry.HrRead].AllowedRoles)
            .Union(CapabilityRegistry.All[CapabilityRegistry.AccountantRead].AllowedRoles);

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_GetPmoReportHandler_actually_filters()
    {
        var organisationRoles = new HashSet<string>();
        var teamRoles = new HashSet<string>();
        foreach (var role in ReachableRoles())
        {
            var (seesOwn, seesStranger) = await VisibilityAsync(role);
            seesOwn.Should().BeTrue($"role '{role}' should always see its own team's project");
            if (seesStranger)
                organisationRoles.Add(role);
            else
                teamRoles.Add(role);
        }

        // "leadership"/"operating_executive" are Directives v2 roles — seeded (dormant) since
        // Phase 1, but no Pulse Engineer can hold them yet (that's a future Directives-port phase).
        organisationRoles.UnionWith(["leadership", "operating_executive"]);

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededTeamRoles = await RolesGrantedScopeAsync("Team");

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' reports.view seed must match exactly the roles GetPmoReportHandler never filters");
        seededTeamRoles.Should().BeEquivalentTo(teamRoles,
            "role_permissions' reports.view seed must match exactly the roles GetPmoReportHandler restricts to their own team");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_or_Team()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'reports.view' and scope not in ('Organisation', 'Team')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation and Team rows are seeded — the real handler has no Department branch at all");
    }

    /// <summary>Returns (sees a project owned by its own team, sees one owned by a wholly unrelated
    /// team).</summary>
    private async Task<(bool SeesOwn, bool SeesStranger)> VisibilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
        var actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
        await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
        var ownProject = await SeedProjectAsync($"Pmo Report Parity Own {role}", ownerTeamId: actorTeam.Id);

        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"Pmo Report Parity Stranger {role}", ownerTeamId: strangerTeam.Id);

        var handler = new GetPmoReportHandler(
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<ISprintRepository>(),
            sp.GetRequiredService<ICheckInRepository>(),
            sp.GetRequiredService<ITimeEntryRepository>(),
            sp.GetRequiredService<IProjectFollowRepository>(),
            sp.GetRequiredService<EngineerWorkloadAssessor>(),
            sp.GetRequiredService<OverworkThresholds>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetPmoReportQuery(role, actor.Id), default);
        var visibleProjectIds = result.Data!.Projects.Select(p => p.ProjectId).ToHashSet();
        return (visibleProjectIds.Contains(ownProject.Id), visibleProjectIds.Contains(strangerProject.Id));
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'reports.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
