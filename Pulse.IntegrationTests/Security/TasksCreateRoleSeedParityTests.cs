using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Application.Overwork;
using Pulse.Application.Tasks.Commands;
using Pulse.Domain.Engineers;
using Pulse.Domain.Tasks;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2, ProjectAccessPolicy batch 5: CreateTaskHandler (tasks.create, plus
/// tasks.personal for the HR/Accountant personal-task carve-out), BulkCreateTasksHandler and
/// ImportTasksHandler (via TaskCreationPolicy) all cut over to resolved permission+scope. No seed
/// correction needed for either key — the "plansWork" role-classification (which still decides the
/// ASSIGNEE/POINTS SHAPE, not access) matches tasks.create's seed exactly.
///
/// A non-personal task in a project the actor has NO relationship to at all (not a member, no
/// assigned task, owned by a wholly unrelated team) isolates the project-access check: a role with
/// Organisation-equivalent access (ProjectAccessPolicy.GlobalRoles) succeeds anyway; TeamLead and the
/// five remaining department heads succeed only against their own realm's project (led-team-owned for
/// TeamLead, same-department for the heads) and are turned away from the stranger project.
/// </summary>
[Collection("Integration")]
public class TasksCreateRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TasksCreateRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] PlansWorkRoles =
    [
        Roles.TeamLead, Roles.ProductManager, Roles.ProjectManager,
        Roles.HeadOfRnD, Roles.HeadOfProduct, Roles.HeadOfDesign, Roles.HeadOfPmo,
        Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_CreateTaskHandler_actually_restricts()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in PlansWorkRoles)
        {
            var (canCreateOwn, canCreateStranger) = await CreateAbilityAsync(role);
            canCreateOwn.Should().BeTrue($"role '{role}' should always create a task in its own realm's project");
            if (canCreateStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("Team")).Union(await RolesGrantedScopeAsync("Department"));

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' tasks.create seed must match exactly the roles that create a task in a project they have no relationship to at all");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' tasks.create seed must match exactly the roles restricted to their own realm's projects");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'tasks.create' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    /// <summary>Returns (can create in its own realm's project, can create in a wholly unrelated one).</summary>
    private async Task<(bool CanCreateOwn, bool CanCreateStranger)> CreateAbilityAsync(string role)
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
            ownRealmProject = await SeedProjectAsync($"Create Parity Own Project {role}", ownerTeamId: ledTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Own Dept Team {role}", department: "Actor Dept");
            ownRealmProject = await SeedProjectAsync($"Create Parity Own Project {role}", ownerTeamId: ownDeptTeam.Id);
        }

        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"Create Parity Stranger Project {role}", ownerTeamId: strangerTeam.Id);

        var handler = new CreateTaskHandler(
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<IAuditLogRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IAppSettings>(),
            sp.GetRequiredService<INotificationDispatcher>(),
            sp.GetRequiredService<OverworkThresholds>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var ownResult = await handler.Handle(new CreateTaskCommand(
            "Create parity task own", null, null, null, ownRealmProject.Id, null, TaskType.Feature, null,
            false, null, null, actor.Id, null, role), default);
        var strangerResult = await handler.Handle(new CreateTaskCommand(
            "Create parity task stranger", null, null, null, strangerProject.Id, null, TaskType.Feature, null,
            false, null, null, actor.Id, null, role), default);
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
            where rp.permission_key = 'tasks.create' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
