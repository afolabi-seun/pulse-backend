using System.Reflection;
using Pulse.Application.Auth;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Escalations.Queries;
using Pulse.Application.Overwork;
using Pulse.Domain.Engineers;
using Pulse.Domain.Tasks;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: escalations.view cut over for GetEscalationsHandler. Added
/// DepartmentScope.TeamEngineerIdsAsync (new building block — Pulse's seed already had team_lead at
/// Team scope from the Phase 1 snapshot, but the handler itself had no Team-scope concept at all
/// before this cutover, only an Organisation/Department split; adopted Cadence's real fix verbatim,
/// adapted to Pulse's own singular DepartmentScope.GetLedTeamAsync).
///
/// GetEscalationsHandler exposes no "was this filtered" flag, so this seeds an overdue task in the
/// actor's own realm AND one for a "stranger" engineer in a department/team completely unrelated to
/// the actor, then checks which are visible. Both visible means Organisation; only the actor's own
/// means Team or Department. Both the catalog entry and the full seed already existed in Pulse from
/// the Phase 1 snapshot — no migration needed, only the handler + controller-gate cutover.
///
/// TeamLead is given a REAL led team — TeamEngineerIdsAsync scopes by led team (or, absent one, the
/// actor's own Engineer.TeamId), not plain team membership.
/// </summary>
[Collection("Integration")]
public class EscalationsRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public EscalationsRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static IEnumerable<string> ReachableRoles() =>
        CapabilityRegistry.All[CapabilityRegistry.TeamLeadOrAbove].AllowedRoles
            .Union(CapabilityRegistry.All[CapabilityRegistry.ExecutiveRead].AllowedRoles)
            .Union(CapabilityRegistry.All[CapabilityRegistry.HrRead].AllowedRoles);

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_GetEscalationsHandler_actually_filters()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in ReachableRoles())
        {
            var (seesOwn, seesStranger) = await EscalationVisibilityAsync(role);
            seesOwn.Should().BeTrue($"role '{role}' should always see escalations in its own realm");
            if (seesStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("Team")).Union(await RolesGrantedScopeAsync("Department"));

        // Dormant Directives v2 roles (held by no real Pulse engineer yet) are seeded at
        // Organisation scope for escalations.view in Pulse's Phase 1 snapshot of Cadence's live
        // seed — fold them in here rather than into ReachableRoles(), which models today's real
        // CapabilityRegistry-gated access, not tomorrow's.
        organisationRoles.UnionWith(["leadership", "operating_executive"]);

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' escalations.view seed must match exactly the roles GetEscalationsHandler never filters");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' escalations.view seed must match exactly the roles GetEscalationsHandler does filter (Team or Department)");
    }

    [Fact]
    public async Task TeamLead_is_seeded_as_Team_scope_and_the_six_others_as_Department()
    {
        (await RolesGrantedScopeAsync("Team")).Should().BeEquivalentTo([Roles.TeamLead]);
        (await RolesGrantedScopeAsync("Department")).Should().BeEquivalentTo(
            [Roles.ProductManager, Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps]);
    }

    [Fact]
    public async Task No_unreachable_role_is_seeded()
    {
        // Dormant Directives v2 roles are a deliberate exception — see the comment on the parity
        // test above.
        var reachable = ReachableRoles().Union(["leadership", "operating_executive"]).ToHashSet();
        var seeded = (await RolesGrantedScopeAsync("Organisation"))
            .Union(await RolesGrantedScopeAsync("Team"))
            .Union(await RolesGrantedScopeAsync("Department"));

        seeded.Except(reachable).Should().BeEmpty(
            "Accountant (and anyone else not in TeamLeadOrAbove/ExecutiveRead/HrRead, leadership, operating_executive) has no access to this endpoint today, so seeding it would be an over-grant");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'escalations.view' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    /// <summary>Returns (sees own-realm escalation, sees stranger escalation).</summary>
    private async Task<(bool SeesOwn, bool SeesStranger)> EscalationVisibilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<PulseDbContext>();

        Engineer actor;
        Guid ownEngineerId;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Actor Team {role}", teamLeadId: actor.Id, department: "Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownEngineerId = actor.Id;
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownMate = await SeedEngineerAsync($"parity_mate_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(ownMate.Id, actorTeam.Id);
            ownEngineerId = ownMate.Id;
        }

        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");
        var stranger = await SeedEngineerAsync($"parity_stranger_{role}@pulse.io", Roles.Engineer);
        await AssignEngineerToTeamAsync(stranger.Id, strangerTeam.Id);

        var project = await SeedProjectAsync($"Escalation Parity Project {role}");
        var ownTask = await SeedOverdueAssignedTaskAsync(db, project.Id, ownEngineerId);
        var strangerTask = await SeedOverdueAssignedTaskAsync(db, project.Id, stranger.Id);

        var handler = new GetEscalationsHandler(
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<OverworkThresholds>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetEscalationsQuery(actor.Id, role), default);
        var visibleIds = result.Data!.Select(e => e.TaskId).ToHashSet();
        return (visibleIds.Contains(ownTask.Id), visibleIds.Contains(strangerTask.Id));
    }

    /// <summary>DueDate/ActivatedAt are set via reflection AFTER Assign, not through Create's dueDate
    /// parameter, because Assign's PromoteFromBacklogIfGroomed auto-bumps a lapsed due date on a
    /// Backlog task forward to "today" — setting it before Assign would have that bump silently
    /// erase the intentionally-overdue date this test needs. ActivatedAt is backdated too, to clear
    /// EscalationLevelCalculator's reactivation grace window so the task actually escalates.</summary>
    private async Task<PulseTask> SeedOverdueAssignedTaskAsync(PulseDbContext db, Guid projectId, Guid assigneeId)
    {
        var task = PulseTask.Create("Escalation parity probe", 3, projectId);
        var nextTaskNumber = (await db.Tasks.Where(t => t.ProjectId == projectId)
            .Select(t => (int?)t.TaskNumber).MaxAsync() ?? 0) + 1;
        task.AssignTaskNumber(nextTaskNumber);
        task.Assign(assigneeId, assigneeId);

        typeof(PulseTask).GetField("<DueDate>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(task, (DateOnly?)DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        typeof(PulseTask).GetField("<ActivatedAt>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(task, DateTime.UtcNow.AddDays(-10));

        db.Tasks.Add(task);
        await db.SaveChangesAsync();
        return task;
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'escalations.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
