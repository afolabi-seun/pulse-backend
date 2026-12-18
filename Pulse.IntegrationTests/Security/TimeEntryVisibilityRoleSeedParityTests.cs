using Pulse.Application.Common.Interfaces;
using Pulse.Application.TimeEntries.Queries;
using Pulse.Domain.Engineers;
using Pulse.Domain.TimeEntries;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: time.view cut over for GetTimeEntryHandler/ListTimeEntriesHandler/
/// GetEngineerTimeActivityHandler via TimeEntryVisibility.CanViewAsync, whose signature changed
/// in place (role-based → resolved Scope-based) since no other consumer depends on the old shape.
/// No seed correction needed — Pulse's time.view seed already matches this method's real
/// classification exactly (ported verbatim from Cadence's own post-fix snapshot). This file proves
/// the seed once, against GetTimeEntryHandler, since all three consumers share the one real method.
///
/// Unlike tasks.view, Engineer/Designer have NO unconditional fallback at all here — the real
/// method hard-denies any target but themselves for those two roles, so they're excluded from the
/// generic own-realm/stranger loop and given their own dedicated test instead.
/// </summary>
[Collection("Integration")]
public class TimeEntryVisibilityRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TimeEntryVisibilityRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly HashSet<string> NonGlobalHeads =
    [
        Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    private static IEnumerable<string> TestableRoles() => Roles.All.Where(r => r is not (Roles.Engineer or Roles.Designer));

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_GetTimeEntryHandler_actually_restricts()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in TestableRoles())
        {
            var (canViewOwn, canViewStranger) = await VisibilityAsync(role);
            canViewOwn.Should().BeTrue($"role '{role}' should always view a time entry in its own realm");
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
            "role_permissions' time.view seed must match exactly the roles that view a time entry they have no relationship to at all");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' time.view seed must match exactly the roles restricted to their own realm");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'time.view' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    [Fact]
    public async Task Engineer_and_Designer_can_never_view_a_teammates_time_entry_only_their_own()
    {
        foreach (var role in new[] { Roles.Engineer, Roles.Designer })
        {
            var team = await SeedTeamAsync($"Time View IC Team {role}", department: "IC Dept");
            var actor = await SeedEngineerAsync($"parity_time_ic_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, team.Id);
            var mate = await SeedEngineerAsync($"parity_time_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, team.Id);

            var ownEntry = await SeedTimeEntryAsync(actor.Id);
            var mateEntry = await SeedTimeEntryAsync(mate.Id);

            (await ViewSucceedsAsync(ownEntry, actor.Id, role)).Should().BeTrue(
                $"role '{role}' can always view their own time entry");
            (await ViewSucceedsAsync(mateEntry, actor.Id, role)).Should().BeFalse(
                $"role '{role}' has no unconditional team-mate fallback for time entries");
        }
    }

    /// <summary>Returns (can view a time entry in its own realm, can view one in a wholly unrelated
    /// realm). TeamLead's own realm is its REAL led team; ProductManager's (Team-scoped, not a lead
    /// mechanic) is its own Engineer.TeamId; a non-global department head's is another team in its
    /// own department; everyone else's realm doesn't matter (Organisation wins regardless).</summary>
    private async Task<(bool CanViewOwn, bool CanViewStranger)> VisibilityAsync(string role)
    {
        Engineer actor, mate, stranger;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_time_actor_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Time View Led Team {role}", teamLeadId: actor.Id, department: "Time Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            mate = await SeedEngineerAsync($"parity_time_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, ledTeam.Id);
        }
        else if (NonGlobalHeads.Contains(role))
        {
            var actorTeam = await SeedTeamAsync($"Time View Actor Team {role}", department: "Time Actor Dept");
            actor = await SeedEngineerAsync($"parity_time_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Time View Own Dept Team {role}", department: "Time Actor Dept");
            mate = await SeedEngineerAsync($"parity_time_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, ownDeptTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Time View Actor Team {role}", department: "Time Actor Dept");
            actor = await SeedEngineerAsync($"parity_time_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            mate = await SeedEngineerAsync($"parity_time_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(mate.Id, actorTeam.Id);
        }

        var strangerTeam = await SeedTeamAsync($"Time View Stranger Team {role}", department: "Time Stranger Dept");
        stranger = await SeedEngineerAsync($"parity_time_stranger_{role}@pulse.io", Roles.Engineer);
        await AssignEngineerToTeamAsync(stranger.Id, strangerTeam.Id);

        var ownEntry = await SeedTimeEntryAsync(mate.Id);
        var strangerEntry = await SeedTimeEntryAsync(stranger.Id);

        var canViewOwn = await ViewSucceedsAsync(ownEntry, actor.Id, role);
        var canViewStranger = await ViewSucceedsAsync(strangerEntry, actor.Id, role);
        return (canViewOwn, canViewStranger);
    }

    private async Task<Guid> SeedTimeEntryAsync(Guid engineerId)
    {
        using var scope = Factory.Services.CreateScope();
        var timeEntries = scope.ServiceProvider.GetRequiredService<ITimeEntryRepository>();
        var entry = TimeEntry.Log(engineerId, DateOnly.FromDateTime(DateTime.UtcNow), TimeEntryCategory.Meeting, null, null, 1m, null);
        await timeEntries.AddAsync(entry, default);
        await timeEntries.SaveChangesAsync(default);
        return entry.Id;
    }

    private async Task<bool> ViewSucceedsAsync(Guid timeEntryId, Guid actorId, string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var handler = new GetTimeEntryHandler(
            sp.GetRequiredService<ITimeEntryRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetTimeEntryQuery(timeEntryId, actorId, role), default);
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
            where rp.permission_key = 'time.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
