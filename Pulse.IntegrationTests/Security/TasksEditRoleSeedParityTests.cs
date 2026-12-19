using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Tasks.Commands;
using Pulse.Domain.Engineers;
using Pulse.Domain.Tasks;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: tasks.edit batch 1 — UpdateTaskHandler, AssignTaskHandler and
/// ReturnTaskToBacklogHandler all cut over to resolved permission+scope, reusing the existing
/// CanAccessTaskAsync Scope-overload (added in the tasks.comment batch). All three share one real
/// method, so this file proves the seed once, against UpdateTaskHandler, same as Cadence's own
/// single parity test for this batch.
///
/// AssignTask has no controller-level gate at all; ReturnToBacklog's controller gate is still
/// role-based ([RequiresCapability(TeamLeadOrAbove)], not yet cut to [RequiresPermission]) —
/// confirmed against Cadence's own current source, which hasn't cut that one over either. Both
/// handlers' own internal TeamLead-own-team restriction (via DepartmentScope.GetLedTeamAsync) is a
/// separate, untouched structural concern, not part of tasks.edit's access gate itself. No seed
/// correction needed.
/// </summary>
[Collection("Integration")]
public class TasksEditRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TasksEditRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] TeamLeadOrAboveTen =
    [
        Roles.TeamLead, Roles.ProductManager, Roles.ProjectManager,
        Roles.HeadOfRnD, Roles.HeadOfProduct, Roles.HeadOfDesign, Roles.HeadOfPmo,
        Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_UpdateTaskHandler_actually_restricts()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in TeamLeadOrAboveTen)
        {
            var (canEditOwn, canEditStranger) = await EditAbilityAsync(role);
            canEditOwn.Should().BeTrue($"role '{role}' should always edit a task in its own realm's project");
            if (canEditStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("Team")).Union(await RolesGrantedScopeAsync("Department"));

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' tasks.edit seed must match exactly the roles that edit a task they have no relationship to at all");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' tasks.edit seed must match exactly the roles restricted to their own realm's tasks");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'tasks.edit' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    /// <summary>Returns (can edit a task in its own realm's project, can edit one in a wholly
    /// unrelated project).</summary>
    private async Task<(bool CanEditOwn, bool CanEditStranger)> EditAbilityAsync(string role)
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
            ownRealmProject = await SeedProjectAsync($"Edit Parity Own Project {role}", ownerTeamId: ledTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Own Dept Team {role}", department: "Actor Dept");
            ownRealmProject = await SeedProjectAsync($"Edit Parity Own Project {role}", ownerTeamId: ownDeptTeam.Id);
        }

        var ownTask = await SeedTaskAsync("Edit parity task own", ownRealmProject.Id);

        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"Edit Parity Stranger Project {role}", ownerTeamId: strangerTeam.Id);
        var strangerTask = await SeedTaskAsync("Edit parity task stranger", strangerProject.Id);

        var handler = new UpdateTaskHandler(
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<IAuditLogRepository>(),
            sp.GetRequiredService<IEscalationEventRepository>(),
            sp.GetRequiredService<IEpicRepository>(),
            sp.GetRequiredService<ITaskDependencyRepository>(),
            sp.GetRequiredService<IAppSettings>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<ISprintRepository>(),
            sp.GetRequiredService<ICheckInRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<Pulse.Application.Notifications.INotificationDispatcher>(),
            sp.GetRequiredService<IRoleAccessResolver>(),
            sp.GetRequiredService<Pulse.Application.Common.Interfaces.IDirectiveRepository>(),
            sp.GetRequiredService<Pulse.Application.Common.Interfaces.IDepartmentRepository>());

        var ownResult = await handler.Handle(new UpdateTaskCommand(
            ownTask.Id, "Edit parity own", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            actor.Id, null, role), default);
        var strangerResult = await handler.Handle(new UpdateTaskCommand(
            strangerTask.Id, "Edit parity stranger", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            actor.Id, null, role), default);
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
            where rp.permission_key = 'tasks.edit' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
