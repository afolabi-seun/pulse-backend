using Pulse.Application.CheckIns.Queries;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.CheckIns;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: checkins.view cut over for GetCheckInHandler/ListCheckInsHandler via
/// CheckInVisibility.CanViewAsync, whose signature changed in place (role-based → resolved
/// Scope-based) — mirrors time.view/TimeEntryVisibility exactly, same role shape. Both the catalog
/// entry and the full seed already existed in Pulse from the Phase 1 snapshot. This file proves the
/// seed once, against GetCheckInHandler, since both consumers share the one real method.
///
/// Unlike tasks.view, Engineer/Designer have NO unconditional fallback at all here — the real
/// method hard-denies any target but themselves for those two roles.
/// </summary>
[Collection("Integration")]
public class CheckinsViewRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public CheckinsViewRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly HashSet<string> NonGlobalHeads =
    [
        Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    private static IEnumerable<string> TestableRoles() => Roles.All.Where(r => r is not (Roles.Engineer or Roles.Designer));

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_GetCheckInHandler_actually_restricts()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in TestableRoles())
        {
            var (canViewOwn, canViewStranger) = await VisibilityAsync(role);
            canViewOwn.Should().BeTrue($"role '{role}' should always view a check-in in its own realm");
            if (canViewStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }

        // "leadership"/"operating_executive" are Directives v2 roles — seeded (dormant) since Phase 1,
        // but no Pulse Engineer can hold them yet (that's a future Directives-port phase).
        organisationRoles.UnionWith(["leadership", "operating_executive"]);

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("Team")).Union(await RolesGrantedScopeAsync("Department"));

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' checkins.view seed must match exactly the roles that view a check-in they have no relationship to at all");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' checkins.view seed must match exactly the roles restricted to their own realm");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'checkins.view' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    [Fact]
    public async Task Engineer_and_Designer_can_never_view_a_teammates_check_in_only_their_own()
    {
        foreach (var role in new[] { Roles.Engineer, Roles.Designer })
        {
            var team = await SeedTeamAsync($"Checkin View IC Team {role}", department: "IC Dept");
            var actor = await SeedEngineerAsync($"parity_checkin_ic_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, team.Id);
            var mate = await SeedEngineerAsync($"parity_checkin_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, team.Id);

            var ownCheckIn = await SeedCheckInRecordAsync(actor.Id);
            var mateCheckIn = await SeedCheckInRecordAsync(mate.Id);

            (await ViewSucceedsAsync(ownCheckIn, actor.Id, role)).Should().BeTrue(
                $"role '{role}' can always view their own check-in");
            (await ViewSucceedsAsync(mateCheckIn, actor.Id, role)).Should().BeFalse(
                $"role '{role}' has no unconditional team-mate fallback for check-ins");
        }
    }

    /// <summary>Returns (can view a check-in in its own realm, can view one in a wholly unrelated
    /// realm). TeamLead's own realm is its REAL led team; ProductManager's (Team-scoped, not a lead
    /// mechanic) is its own Engineer.TeamId; a non-global department head's is another team in its
    /// own department; everyone else's realm doesn't matter (Organisation wins regardless).</summary>
    private async Task<(bool CanViewOwn, bool CanViewStranger)> VisibilityAsync(string role)
    {
        Engineer actor, mate, stranger;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_checkin_actor_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Checkin View Led Team {role}", teamLeadId: actor.Id, department: "Checkin Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            mate = await SeedEngineerAsync($"parity_checkin_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, ledTeam.Id);
        }
        else if (NonGlobalHeads.Contains(role))
        {
            var actorTeam = await SeedTeamAsync($"Checkin View Actor Team {role}", department: "Checkin Actor Dept");
            actor = await SeedEngineerAsync($"parity_checkin_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Checkin View Own Dept Team {role}", department: "Checkin Actor Dept");
            mate = await SeedEngineerAsync($"parity_checkin_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, ownDeptTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Checkin View Actor Team {role}", department: "Checkin Actor Dept");
            actor = await SeedEngineerAsync($"parity_checkin_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            mate = await SeedEngineerAsync($"parity_checkin_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, actorTeam.Id);
        }

        var strangerTeam = await SeedTeamAsync($"Checkin View Stranger Team {role}", department: "Checkin Stranger Dept");
        stranger = await SeedEngineerAsync($"parity_checkin_stranger_{role}@pulse.io", Roles.Engineer);
        await AssignEngineerToTeamAsync(stranger.Id, strangerTeam.Id);

        var ownCheckIn = await SeedCheckInRecordAsync(mate.Id);
        var strangerCheckIn = await SeedCheckInRecordAsync(stranger.Id);

        var canViewOwn = await ViewSucceedsAsync(ownCheckIn, actor.Id, role);
        var canViewStranger = await ViewSucceedsAsync(strangerCheckIn, actor.Id, role);
        return (canViewOwn, canViewStranger);
    }

    private async Task<Guid> SeedCheckInRecordAsync(Guid engineerId)
    {
        using var scope = Factory.Services.CreateScope();
        var checkIns = scope.ServiceProvider.GetRequiredService<ICheckInRepository>();
        var checkIn = CheckIn.Submit(engineerId, DateOnly.FromDateTime(DateTime.UtcNow), "Done parity work", "More parity work", null);
        await checkIns.AddAsync(checkIn, default);
        await checkIns.SaveChangesAsync(default);
        return checkIn.Id;
    }

    private async Task<bool> ViewSucceedsAsync(Guid checkInId, Guid actorId, string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var handler = new GetCheckInHandler(
            sp.GetRequiredService<ICheckInRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetCheckInQuery(checkInId, actorId, role), default);
        return result.IsSuccess;
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'checkins.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
