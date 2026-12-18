using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Application.Tasks.Commands;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2, ProjectAccessPolicy batch 5: LoanTaskHandler cut over to resolved
/// "tasks.loan" permission+scope; LoanTask/LoanSubtask's controller actions both get the floor gate
/// too, mirroring Cadence exactly — but LoanSubtaskHandler's own internal check stays role-based,
/// since Cadence itself never cut that one over either (confirmed by reading its live source; no
/// RB-20 commit ever touched LoanSubtaskCommand.cs). A realistic, otherwise-valid loan (current
/// assignee in one department, an active target engineer in a genuinely different department,
/// neither QA-flagged) isolates the role check as the only thing that can still fail: an
/// Organisation-scoped role succeeds against any current assignee; TeamLead succeeds only when the
/// current assignee is a member of its own REAL led team (Team scope) — given no led team at all, it
/// is denied outright, not treated as unscoped. No seed correction needed.
/// </summary>
[Collection("Integration")]
public class TasksLoanRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TasksLoanRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] OrganisationRoles =
    [
        Roles.HeadOfRnD, Roles.HeadOfProduct, Roles.HeadOfDesign, Roles.HeadOfPmo,
        Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps, Roles.ProjectManager,
    ];

    private static readonly string[] RolesToCheck = [.. OrganisationRoles, Roles.TeamLead];

    [Fact]
    public async Task Role_permissions_grants_scopes_that_exactly_match_what_LoanTaskHandler_actually_restricts()
    {
        var organisationRoles = new HashSet<string>();
        var teamRoles = new HashSet<string>();
        foreach (var role in RolesToCheck)
        {
            var (canLoanOwn, canLoanStranger) = await LoanAbilityAsync(role);
            if (canLoanStranger)
                organisationRoles.Add(role);
            else if (canLoanOwn)
                teamRoles.Add(role);
        }

        var seededOrganisationRoles = await RolesGrantedScopeAsync("Organisation");
        var seededTeamRoles = await RolesGrantedScopeAsync("Team");

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' tasks.loan seed must match exactly the roles LoanTaskHandler never restricts to a led team");
        seededTeamRoles.Should().BeEquivalentTo(teamRoles,
            "role_permissions' tasks.loan seed must match exactly the roles LoanTaskHandler restricts to their own led team");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_or_Team()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'tasks.loan' and scope not in ('Organisation', 'Team')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation and Team rows are seeded for this permission");
    }

    /// <summary>Returns (can loan a task currently assigned to a member of its own realm, can loan one
    /// assigned to a wholly unrelated engineer). TeamLead's own realm is a REAL led team; for the
    /// Organisation-flat roles the "own realm" assignee is just another ordinary engineer — the role
    /// bypasses the led-team check entirely either way.</summary>
    private async Task<(bool CanLoanOwn, bool CanLoanStranger)> LoanAbilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Engineer actor;
        Engineer ownRealmAssignee;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Led Team {role}", teamLeadId: actor.Id, department: "Dept A");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownRealmAssignee = await SeedEngineerAsync($"parity_own_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(ownRealmAssignee.Id, ledTeam.Id);
        }
        else
        {
            // No team at all — irrelevant for the Organisation-flat roles, which bypass the led-team
            // check entirely.
            actor = await SeedEngineerAsync($"parity_actor_{role}@pulse.io", role);
            var ownTeam = await SeedTeamAsync($"Own Team {role}", department: "Dept A");
            ownRealmAssignee = await SeedEngineerAsync($"parity_own_{role}@pulse.io", Roles.Engineer);
            await AssignEngineerToTeamAsync(ownRealmAssignee.Id, ownTeam.Id);
        }

        var deptBTeam = await SeedTeamAsync($"Dept B Team {role}", department: "Dept B");
        var strangerAssignee = await SeedEngineerAsync($"parity_target_{role}@pulse.io", Roles.Engineer);
        await AssignEngineerToTeamAsync(strangerAssignee.Id, deptBTeam.Id);

        var target = await SeedEngineerAsync($"parity_loan_target_{role}@pulse.io", Roles.Engineer);

        var project = await SeedProjectAsync($"Loan Parity Project {role}");
        var ownTask = await SeedTaskAsync("Loan parity task own", project.Id, assigneeId: ownRealmAssignee.Id);
        var strangerTask = await SeedTaskAsync("Loan parity task stranger", project.Id, assigneeId: strangerAssignee.Id);

        var handler = new LoanTaskHandler(
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IAuditLogRepository>(),
            sp.GetRequiredService<IEscalationEventRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<INotificationDispatcher>(),
            sp.GetRequiredService<IAppSettings>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var ownResult = await handler.Handle(new LoanTaskCommand(ownTask.Id, target.Id, "Parity probe", actor.Id, null, role), default);
        var strangerResult = await handler.Handle(new LoanTaskCommand(strangerTask.Id, target.Id, "Parity probe", actor.Id, null, role), default);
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
            where rp.permission_key = 'tasks.loan' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
