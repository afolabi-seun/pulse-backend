using Pulse.Application.Auth;
using Pulse.Application.CheckIns.Queries;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: parity proof for standup.view, ported from Cadence's own
/// StandupViewRoleSeedParityTests. GetStandupSummaryHandler never refuses the request outright - it
/// SCOPES the roster of engineers it builds the digest from ("baseEngineers") - so visibility is
/// proven by whether an unchecked-in engineer on the actor's own realm, vs. one on a wholly unrelated
/// team, shows up in the returned MissingEngineers list.
///
/// Reachable roles are exactly the OLD controller gate's set - TeamLeadOrAbove (10 roles) plus the
/// three org-wide read-only capabilities (Executive/HR/Accountant) - now [RequiresPermission]'s own
/// floor, same 13 roles either way, plus the two dormant Directives-v2 roles (leadership/
/// operating_executive) the seed also grants at Organisation scope - same wrinkle every other batch
/// this session hit. Engineer/Designer cannot reach this endpoint at all.
///
/// TeamLead and ProductManager share the SAME "Team" branch in the real handler, and that branch is
/// driven by the caller's own Engineer.TeamId (team MEMBERSHIP), unlike every other TeamLead-scoped
/// permission in this codebase, which uses a LED team instead - so the actor here is seeded as a plain
/// team MEMBER via AssignEngineerToTeamAsync, not necessarily its lead, to prove the real mechanism.
/// </summary>
[Collection("Integration")]
public class StandupViewRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public StandupViewRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly HashSet<string> NonGlobalHeads =
    [
        Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    // leadership/operating_executive hold no live Pulse engineer yet (Directives v2 isn't ported
    // here - that's Phase 4) but ARE seeded at Organisation scope for this key, same as every other
    // dormant-role wrinkle this session - folded into the expected set rather than modeled into
    // ReachableRoles(), which reflects today's real reachable roles.
    private static IEnumerable<string> ReachableRoles() =>
        CapabilityRegistry.All[CapabilityRegistry.TeamLeadOrAbove].AllowedRoles
            .Union(CapabilityRegistry.All[CapabilityRegistry.ExecutiveRead].AllowedRoles)
            .Union(CapabilityRegistry.All[CapabilityRegistry.HrRead].AllowedRoles)
            .Union(CapabilityRegistry.All[CapabilityRegistry.AccountantRead].AllowedRoles);

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_GetStandupSummaryHandler_actually_restricts()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in ReachableRoles())
        {
            var (seesOwn, seesStranger) = await VisibilityAsync(role);
            seesOwn.Should().BeTrue($"role '{role}' should always see a missing engineer in its own realm");
            if (seesStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }
        organisationRoles.UnionWith(["leadership", "operating_executive"]);

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("Team")).Union(await RolesGrantedScopeAsync("Department"));

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' standup.view seed must match exactly the roles GetStandupSummaryHandler never filters, plus the dormant Directives-v2 roles");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' standup.view seed must match exactly the roles GetStandupSummaryHandler restricts to their own realm");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'standup.view' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded — the real handler has no other branch");
    }

    /// <summary>Returns (sees an unchecked-in engineer in its own realm, sees one on a wholly
    /// unrelated team). A non-global head's own realm is ANOTHER team in its own department (proving
    /// the real department match, not mere same-team coincidence); everyone else's (TeamLead,
    /// ProductManager, and the Organisation-equivalent roles alike) is their own team.</summary>
    private async Task<(bool SeesOwn, bool SeesStranger)> VisibilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Engineer actor;
        Engineer ownRealmMissing;
        if (NonGlobalHeads.Contains(role))
        {
            var actorTeam = await SeedTeamAsync($"Standup Actor Team {role}", department: "Standup Actor Dept");
            actor = await SeedEngineerAsync($"standup_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Standup Own Dept Team {role}", department: "Standup Actor Dept");
            ownRealmMissing = await SeedEngineerAsync($"standup_own_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(ownRealmMissing.Id, ownDeptTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Standup Actor Team {role}", department: "Standup Actor Dept");
            actor = await SeedEngineerAsync($"standup_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            ownRealmMissing = await SeedEngineerAsync($"standup_own_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(ownRealmMissing.Id, actorTeam.Id);
        }

        var strangerTeam = await SeedTeamAsync($"Standup Stranger Team {role}", department: "Standup Stranger Dept");
        var strangerMissing = await SeedEngineerAsync($"standup_stranger_{role}@pulse.io", Roles.Engineer);
        await AssignEngineerToTeamAsync(strangerMissing.Id, strangerTeam.Id);

        var handler = new GetStandupSummaryHandler(
            sp.GetRequiredService<ICheckInRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetStandupSummaryQuery(null, null, role, actor.Id, Limit: 200), default);
        result.IsSuccess.Should().BeTrue();

        var missingIds = result.Data!.MissingEngineers.Select(m => m.Id).ToHashSet();
        return (missingIds.Contains(ownRealmMissing.Id), missingIds.Contains(strangerMissing.Id));
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'standup.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
