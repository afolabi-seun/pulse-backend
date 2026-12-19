using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Estimation.Commands;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: estimation.vote cut over for SubmitVoteHandler. It calls
/// ProjectAccessPolicy.CanAccessTaskAsync directly — the exact same mechanism already proven for
/// tasks.edit/tasks.comment — with no Executive/HR/Accountant bypass of any kind, so this reduces
/// to one flat scope per role, the same shape as tasks.edit's own seed. Both the catalog entry and
/// the seed data already existed in Pulse from the Phase 1 snapshot (Cadence added this key
/// 2026-12-07, before Phase 1's 2026-12-09 snapshot) — no migration or seed correction needed here,
/// only the handler cutover.
///
/// EstimationController gates SubmitVote with nothing beyond [EngineerAuth] (any authenticated
/// staff member), so every one of the 15 real roles is reachable and checked here, same as
/// tasks.view's parity test.
/// </summary>
[Collection("Integration")]
public class EstimationVoteRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public EstimationVoteRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    /// <summary>The five department heads whose ProjectAccessPolicy classification is Department
    /// scope — unlike HeadOfPmo/HeadOfProduct, which are GlobalRoles (Organisation, unconditional).</summary>
    private static readonly HashSet<string> NonGlobalHeads =
    [
        Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_SubmitVoteHandler_actually_restricts()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in Roles.All)
        {
            var (canVoteOwn, canVoteStranger) = await VoteAbilityAsync(role);
            canVoteOwn.Should().BeTrue($"role '{role}' should always vote on a task in its own realm's project");
            if (canVoteStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }

        // Engineer, Designer, Executive, HR and Accountant all fall through to the unconditional
        // plain-IC own-team match — no row is seeded for any of them, same choice already made for
        // tasks.edit/tasks.view's equivalent unseeded roles. Unlike tasks.view, SubmitVoteHandler has
        // no IsOrgReadOnlyViewer bypass at all, so Executive/HR/Accountant land here too, not in the
        // organisation-wide bucket.
        restrictedRoles.ExceptWith([
            Roles.Engineer, Roles.Designer, Roles.Executive, Roles.HR, Roles.Accountant,
            Roles.Leadership, Roles.OperatingExecutive,
        ]);

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("Team")).Union(await RolesGrantedScopeAsync("Department"));

        // Unlike tasks.view/wiki.view, the two Directives v2 roles (leadership,
        // operating_executive) carry no estimation.vote grant at all — Cadence's own migration
        // never touched them either, confirmed directly against RoleCatalogSeed.cs.
        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' estimation.vote seed must match exactly the roles that vote on a task they have no relationship to at all");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' estimation.vote seed must match exactly the roles restricted to their own realm's tasks, besides the deliberately-unseeded unconditional fallback roles");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'estimation.vote' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    /// <summary>Returns (can vote on a task in its own realm's project, can vote on one in a wholly
    /// unrelated project). TeamLead's "own realm" is a project owned by its led team; a non-global
    /// department head's is a project owned by ANOTHER team in its own department (proving the real
    /// department match); everyone else's is a project owned by their own team.</summary>
    private async Task<(bool CanVoteOwn, bool CanVoteStranger)> VoteAbilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Engineer actor;
        Pulse.Domain.Projects.Project ownRealmProject;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_vote_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Vote Actor Team {role}", teamLeadId: actor.Id, department: "Vote Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownRealmProject = await SeedProjectAsync($"Vote Parity Own {role}", ownerTeamId: ledTeam.Id);
        }
        else if (NonGlobalHeads.Contains(role))
        {
            var actorTeam = await SeedTeamAsync($"Vote Actor Team {role}", department: "Vote Actor Dept");
            actor = await SeedEngineerAsync($"parity_vote_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Vote Own Dept Team {role}", department: "Vote Actor Dept");
            ownRealmProject = await SeedProjectAsync($"Vote Parity Own {role}", ownerTeamId: ownDeptTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Vote Actor Team {role}", department: "Vote Actor Dept");
            actor = await SeedEngineerAsync($"parity_vote_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            ownRealmProject = await SeedProjectAsync($"Vote Parity Own {role}", ownerTeamId: actorTeam.Id);
        }

        var ownTask = await SeedTaskAsync("Vote parity task own", ownRealmProject.Id);

        var strangerTeam = await SeedTeamAsync($"Vote Stranger Team {role}", department: "Vote Stranger Dept");
        var strangerProject = await SeedProjectAsync($"Vote Parity Stranger {role}", ownerTeamId: strangerTeam.Id);
        var strangerTask = await SeedTaskAsync("Vote parity task stranger", strangerProject.Id);

        var handler = new SubmitVoteHandler(
            sp.GetRequiredService<IEstimationRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var ownResult = await handler.Handle(new SubmitVoteCommand(ownTask.Id, actor.Id, 5, role), default);
        var strangerResult = await handler.Handle(new SubmitVoteCommand(strangerTask.Id, actor.Id, 5, role), default);
        return (ownResult.IsSuccess, strangerResult.IsSuccess);
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'estimation.vote' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
