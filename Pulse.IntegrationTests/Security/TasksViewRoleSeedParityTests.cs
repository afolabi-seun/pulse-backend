using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Tasks.Queries;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: tasks.view cut over for GetTaskHandler, GetSubtasksHandler,
/// GetTaskMentionCandidatesHandler, GetTaskDependenciesHandler, GetTaskTimeSummaryHandler,
/// GetEstimationHandler — all six share the identical `IsOrgReadOnlyViewer || CanViewTaskAsync`
/// shape, each with its own extra unconditional grant (loaned-subtask-assignee for
/// GetSubtasksHandler, the task creator for mention candidates, estimation-approval-authorization
/// for GetEstimationHandler) left untouched since each is a different concern from visibility
/// itself. No seed correction needed — Pulse's seed already carries the corrected Team/Department
/// split (ported from Cadence's own post-fix snapshot). This file proves the seed only against
/// GetTaskHandler, same as Cadence's own single parity test for all six consumers — they share one
/// real method (CanViewTaskAsync), so one proof covers all of them.
///
/// A task in a project the actor has no relationship to at all isolates the access check: a role
/// with Organisation-equivalent access reads it anyway. A second, own-realm task tells "sees
/// nothing" apart from "sees only its own realm". Every one of the 15 real roles is checked —
/// GetTask has no controller-level gate at all, so Engineer/Designer are reachable here too, via
/// the plain-IC own-team fallback (deliberately left unseeded, same as projects.view/wiki.view).
/// </summary>
[Collection("Integration")]
public class TasksViewRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TasksViewRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_GetTaskHandler_actually_filters()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in Roles.All)
        {
            var (canViewOwn, canViewStranger) = await VisibilityAsync(role);
            canViewOwn.Should().BeTrue($"role '{role}' should always view a task in its own realm's project");
            if (canViewStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }

        // Engineer/Designer really are restricted to their own team (confirmed above, via the real
        // handler) — but deliberately left unseeded: their access is the Scope model's unconditional
        // plain-IC fallback, which doesn't translate to a flat seeded row, same choice made for
        // projects.view/wiki.view.
        restrictedRoles.ExceptWith([Roles.Engineer, Roles.Designer]);

        // "leadership"/"operating_executive" are Directives v2 roles — seeded (dormant) since Phase 1,
        // but no Pulse Engineer can hold them yet (that's a future Directives-port phase).
        organisationRoles.UnionWith(["leadership", "operating_executive"]);

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("Team")).Union(await RolesGrantedScopeAsync("Department"));

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' tasks.view seed must match exactly the roles that view a task they have no relationship to at all");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' tasks.view seed must match exactly the roles that view only their own realm's tasks, besides Engineer/Designer's deliberately-unseeded unconditional fallback");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'tasks.view' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    private static readonly HashSet<string> NonGlobalHeads =
    [
        Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    private async Task<(bool CanViewOwn, bool CanViewStranger)> VisibilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Engineer actor;
        Pulse.Domain.Projects.Project ownRealmProject;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Actor Team {role}", teamLeadId: actor.Id, department: "Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownRealmProject = await SeedProjectAsync($"Task View Parity Own {role}", ownerTeamId: ledTeam.Id);
        }
        else if (NonGlobalHeads.Contains(role))
        {
            var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Own Dept Team {role}", department: "Actor Dept");
            ownRealmProject = await SeedProjectAsync($"Task View Parity Own {role}", ownerTeamId: ownDeptTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            ownRealmProject = await SeedProjectAsync($"Task View Parity Own {role}", ownerTeamId: actorTeam.Id);
        }

        var ownTask = await SeedTaskAsync("View parity task own", ownRealmProject.Id);

        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"Task View Parity Stranger {role}", ownerTeamId: strangerTeam.Id);
        var strangerTask = await SeedTaskAsync("View parity task stranger", strangerProject.Id);

        var handler = new GetTaskHandler(
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<ISubtaskRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IRoleAccessResolver>(),
            sp.GetRequiredService<Pulse.Application.Common.Interfaces.IDirectiveRepository>());

        var ownResult = await handler.Handle(new GetTaskQuery(ownTask.Id, actor.Id, role), default);
        var strangerResult = await handler.Handle(new GetTaskQuery(strangerTask.Id, actor.Id, role), default);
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
            where rp.permission_key = 'tasks.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
