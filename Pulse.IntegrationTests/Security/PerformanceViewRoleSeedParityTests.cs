using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Overwork;
using Pulse.Application.Performance.Queries;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: performance.view cut over for GetTeamPerformanceHandler/
/// GetProjectPerformanceHandler. Both already had an unconditional Executive/HR bypass (their own
/// explicit role check, not joined to ProjectAccessPolicy.GlobalRoles since that set also gates
/// writes elsewhere) — left untouched; only the resolved-scope check beneath it was cut over. Both
/// controller floor gates moved from role-based [RequiresCapability] to
/// [RequiresPermission("performance.view", ...)] — verified the old role sets (TeamLeadOrAbove+
/// ExecutiveRead+HrRead for the team route, PmOrAbove+ExecutiveRead+HrRead for the project route)
/// match the seed's Team-or-wider / Department-or-wider sets exactly. Both the catalog entry and
/// the full seed already existed in Pulse from the Phase 1 snapshot — no migration needed.
///
/// Calls each real handler directly against a "stranger" team/project the actor has no relationship
/// to at all — a role with Organisation-equivalent access succeeds regardless; Team/Department-scoped
/// roles succeed only against their own realm. GetProjectPerformanceHandler shares the same seed as
/// GetTeamPerformanceHandler (one row per role, read by both) but is proven separately as a
/// genuinely different real method — its controller route is gated at a Department floor, so
/// TeamLead (Team-scoped) can never reach it in practice and has nothing to prove there.
/// </summary>
[Collection("Integration")]
public class PerformanceViewRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public PerformanceViewRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] OrganisationRoles =
        ["head_of_pmo", "project_manager", "product_manager", "head_of_product", "executive", "hr",
         // Directives v2 roles — dormant (seeded) since Phase 1, no Pulse Engineer can hold them yet.
         "leadership", "operating_executive"];
    private static readonly string[] DepartmentRoles =
        ["head_of_rd", "head_of_design", "head_of_functional", "head_of_core_banking", "head_of_infra_devops"];
    private static readonly string[] OwnRoles = [Roles.Accountant, Roles.Designer, Roles.Engineer];

    [Theory]
    [InlineData(Roles.HeadOfPmo)]
    [InlineData(Roles.ProjectManager)]
    [InlineData(Roles.ProductManager)]
    [InlineData(Roles.HeadOfProduct)]
    [InlineData(Roles.Executive)]
    [InlineData(Roles.HR)]
    public async Task Organisation_scope_role_can_access_a_completely_unrelated_team(string role)
    {
        var actor = await SeedEngineerAsync($"parity_perf_{role}@pulse.io", role);
        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");

        (await CanAccessTeamAsync(role, actor.Id, strangerTeam.Id)).Should().BeTrue(
            $"role '{role}' is Organisation-scoped for performance.view and should see any team");
    }

    [Theory]
    [InlineData(Roles.HeadOfRnD)]
    [InlineData(Roles.HeadOfDesign)]
    [InlineData(Roles.HeadOfFunctional)]
    [InlineData(Roles.HeadOfCoreBanking)]
    [InlineData(Roles.HeadOfInfraDevOps)]
    public async Task Department_scope_role_can_access_their_own_departments_team_but_not_an_unrelated_one(string role)
    {
        var ownTeam = await SeedTeamAsync($"Own Team {role}", department: "Own Dept");
        var actor = await SeedEngineerAsync($"parity_perf_{role}@pulse.io", role);
        await AssignEngineerToTeamAsync(actor.Id, ownTeam.Id);
        var sameDeptTeam = await SeedTeamAsync($"Same Dept Team {role}", department: "Own Dept");
        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");

        (await CanAccessTeamAsync(role, actor.Id, sameDeptTeam.Id)).Should().BeTrue(
            $"role '{role}' is Department-scoped and should see another team in its own department");
        (await CanAccessTeamAsync(role, actor.Id, strangerTeam.Id)).Should().BeFalse(
            $"role '{role}' is Department-scoped and should not see an unrelated department's team");
    }

    [Fact]
    public async Task Team_scope_role_can_access_their_own_led_team_but_not_an_unrelated_one()
    {
        var actor = await SeedEngineerAsync($"parity_perf_{Roles.TeamLead}@pulse.io", Roles.TeamLead);
        var ledTeam = await SeedTeamAsync($"Led Team {Roles.TeamLead}", teamLeadId: actor.Id, department: "Own Dept");
        await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
        var strangerTeam = await SeedTeamAsync($"Stranger Team {Roles.TeamLead}", department: "Stranger Dept");

        (await CanAccessTeamAsync(Roles.TeamLead, actor.Id, ledTeam.Id)).Should().BeTrue(
            $"role '{Roles.TeamLead}' is Team-scoped and should see its own led team");
        (await CanAccessTeamAsync(Roles.TeamLead, actor.Id, strangerTeam.Id)).Should().BeFalse(
            $"role '{Roles.TeamLead}' is Team-scoped and should not see an unrelated team");
    }

    [Theory]
    [InlineData(Roles.HeadOfPmo)]
    [InlineData(Roles.ProjectManager)]
    [InlineData(Roles.ProductManager)]
    [InlineData(Roles.HeadOfProduct)]
    [InlineData(Roles.Executive)]
    [InlineData(Roles.HR)]
    public async Task Organisation_scope_role_can_access_a_completely_unrelated_project(string role)
    {
        var actor = await SeedEngineerAsync($"parity_perf_proj_{role}@pulse.io", role);
        var strangerTeam = await SeedTeamAsync($"Stranger Project Team {role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"Stranger Project {role}", ownerTeamId: strangerTeam.Id);

        (await CanAccessProjectAsync(role, actor.Id, strangerProject.Id)).Should().BeTrue(
            $"role '{role}' is Organisation-scoped for performance.view and should see any project");
    }

    [Theory]
    [InlineData(Roles.HeadOfRnD)]
    [InlineData(Roles.HeadOfDesign)]
    [InlineData(Roles.HeadOfFunctional)]
    [InlineData(Roles.HeadOfCoreBanking)]
    [InlineData(Roles.HeadOfInfraDevOps)]
    public async Task Department_scope_role_can_access_their_own_departments_project_but_not_an_unrelated_one(string role)
    {
        var ownTeam = await SeedTeamAsync($"Own Project Team {role}", department: "Own Proj Dept");
        var actor = await SeedEngineerAsync($"parity_perf_proj_{role}@pulse.io", role);
        await AssignEngineerToTeamAsync(actor.Id, ownTeam.Id);
        var sameDeptTeam = await SeedTeamAsync($"Same Dept Project Team {role}", department: "Own Proj Dept");
        var sameDeptProject = await SeedProjectAsync($"Same Dept Project {role}", ownerTeamId: sameDeptTeam.Id);
        var strangerTeam = await SeedTeamAsync($"Stranger Project Team {role}", department: "Stranger Proj Dept");
        var strangerProject = await SeedProjectAsync($"Stranger Project {role}", ownerTeamId: strangerTeam.Id);

        (await CanAccessProjectAsync(role, actor.Id, sameDeptProject.Id)).Should().BeTrue(
            $"role '{role}' is Department-scoped and should see another project in its own department");
        (await CanAccessProjectAsync(role, actor.Id, strangerProject.Id)).Should().BeFalse(
            $"role '{role}' is Department-scoped and should not see an unrelated department's project");
    }

    [Fact]
    public async Task Role_permissions_has_exactly_these_scopes_for_performance_view()
    {
        (await RolesGrantedScopeAsync("Organisation")).Should().BeEquivalentTo(OrganisationRoles);
        (await RolesGrantedScopeAsync("Team")).Should().BeEquivalentTo([Roles.TeamLead]);
        (await RolesGrantedScopeAsync("Department")).Should().BeEquivalentTo(DepartmentRoles);
        // Accountant/Designer/Engineer are Own-scoped (their own performance only, via
        // GetMyPerformanceQuery) — TeamLeadOrAbove/PmOrAbove/ExecutiveRead/HrRead exclude all three,
        // so none of them can reach GetTeamPerformanceHandler/GetProjectPerformanceHandler at all.
        (await RolesGrantedScopeAsync("Own")).Should().BeEquivalentTo(OwnRoles);
    }

    private async Task<bool> CanAccessTeamAsync(string role, Guid actorId, Guid teamId)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var handler = new GetTeamPerformanceHandler(
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IEscalationEventRepository>(),
            sp.GetRequiredService<ICheckInRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<OverworkThresholds>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetTeamPerformanceQuery(teamId, null, actorId, role), default);
        return result.IsSuccess;
    }

    private async Task<bool> CanAccessProjectAsync(string role, Guid actorId, Guid projectId)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var handler = new GetProjectPerformanceHandler(
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IEscalationEventRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetProjectPerformanceQuery(projectId, actorId, role), default);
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
            where rp.permission_key = 'performance.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
