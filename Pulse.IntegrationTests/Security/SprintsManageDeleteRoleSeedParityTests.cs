using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2, ProjectAccessPolicy batch 4: UpdateSprintHandler (sprints.manage) and
/// DeleteSprintHandler (sprints.delete) cut over to resolved permission+scope, reusing
/// CanAccessTeamAsync's Scope-accepting overload. Both keys needed NO seed correction — Pulse's
/// SprintCreatorOrAbove-gated UpdateSprint (ProductManager, ProjectManager, HeadOfPmo, HeadOfProduct,
/// HeadOfFunctional) and AnyHead-gated DeleteSprint (all 7 heads) already matched the Cadence-derived
/// seed's role sets exactly.
/// </summary>
[Collection("Integration")]
public class SprintsManageDeleteRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public SprintsManageDeleteRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] ManageOrganisationRoles =
        [Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProductManager, Roles.ProjectManager];
    private static readonly string[] ManageDepartmentRoles = [Roles.HeadOfFunctional];

    private static readonly string[] DeleteOrganisationRoles = [Roles.HeadOfPmo, Roles.HeadOfProduct];
    private static readonly string[] DeleteDepartmentRoles =
        [Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    [Fact]
    public async Task Sprints_manage_seed_matches_exactly_the_old_SprintCreatorOrAbove_capability()
    {
        var organisationRoles = await RolesGrantedScopeAsync("sprints.manage", "Organisation");
        var departmentRoles = await RolesGrantedScopeAsync("sprints.manage", "Department");

        organisationRoles.Should().BeEquivalentTo(ManageOrganisationRoles);
        departmentRoles.Should().BeEquivalentTo(ManageDepartmentRoles);
    }

    [Fact]
    public async Task Sprints_delete_seed_matches_exactly_the_old_AnyHead_capability()
    {
        var organisationRoles = await RolesGrantedScopeAsync("sprints.delete", "Organisation");
        var departmentRoles = await RolesGrantedScopeAsync("sprints.delete", "Department");

        organisationRoles.Should().BeEquivalentTo(DeleteOrganisationRoles);
        departmentRoles.Should().BeEquivalentTo(DeleteDepartmentRoles);
    }

    [Theory]
    [MemberData(nameof(ManageOrganisationRolesData))]
    public async Task Organisation_seeded_manage_role_can_update_a_sprint_with_no_relationship_to_it(string role)
    {
        (await CanUpdateSprintAsync(role, ownTeam: false)).Should().BeTrue(
            $"role '{role}' is in ProjectAccessPolicy.GlobalRoles");
    }

    public static IEnumerable<object[]> ManageOrganisationRolesData() => ManageOrganisationRoles.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(ManageDepartmentRolesData))]
    public async Task Department_seeded_manage_role_cannot_update_an_unrelated_departments_sprint_but_can_update_their_own(string role)
    {
        (await CanUpdateSprintAsync(role, ownTeam: false)).Should().BeFalse(
            $"role '{role}' is Department-scoped, not Organisation");
        (await CanUpdateSprintAsync(role, ownTeam: true)).Should().BeTrue(
            $"role '{role}' should still reach a sprint owned by their own department's team");
    }

    public static IEnumerable<object[]> ManageDepartmentRolesData() => ManageDepartmentRoles.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(DeleteOrganisationRolesData))]
    public async Task Organisation_seeded_delete_role_can_delete_a_planning_sprint_with_no_relationship_to_it(string role)
    {
        (await CanDeletePlanningSprintAsync(role, ownTeam: false)).Should().BeTrue(
            $"role '{role}' is in ProjectAccessPolicy.GlobalRoles");
    }

    public static IEnumerable<object[]> DeleteOrganisationRolesData() => DeleteOrganisationRoles.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(DeleteDepartmentRolesData))]
    public async Task Department_seeded_delete_role_cannot_delete_an_unrelated_departments_sprint_but_can_delete_their_own(string role)
    {
        (await CanDeletePlanningSprintAsync(role, ownTeam: false)).Should().BeFalse(
            $"role '{role}' is Department-scoped, not Organisation");
        (await CanDeletePlanningSprintAsync(role, ownTeam: true)).Should().BeTrue(
            $"role '{role}' should still reach a sprint owned by their own department's team");
    }

    public static IEnumerable<object[]> DeleteDepartmentRolesData() => DeleteDepartmentRoles.Select(r => new object[] { r });

    /// <summary>A teamless actor falls back to "unscoped" in CanAccessTeamAsync's Scope.Department
    /// branch — give the actor a real team, in a DIFFERENT department than the stranger sprint's, so
    /// the ownTeam:false case actually exercises the department MISMATCH, not the no-team fallback.</summary>
    private async Task<bool> CanUpdateSprintAsync(string role, bool ownTeam)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var actorTeam = await SeedTeamAsync($"Actor Dept Team {role}-{ownTeam}-manage", department: "Actor Dept");
        var actor = await SeedEngineerAsync($"sprint_manage_{role}_{ownTeam}@pulse.io", role);
        await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);

        var strangerTeam = await SeedTeamAsync($"Stranger Dept Team {role}-{ownTeam}-manage", department: "Stranger Dept");
        var sprintTeam = ownTeam ? actorTeam : strangerTeam;
        var sprint = await SeedSprintAsync(sprintTeam.Id, $"Sprint Manage Parity {role}-{ownTeam}");

        var handler = new Pulse.Application.Sprints.Commands.UpdateSprintHandler(
            sp.GetRequiredService<ISprintRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IAuditLogRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new Pulse.Application.Sprints.Commands.UpdateSprintCommand(
            sprint.Id, "New name", null, null, null, null, null, null, null, null, actor.Id, null, role), default);
        return result.IsSuccess;
    }

    private async Task<bool> CanDeletePlanningSprintAsync(string role, bool ownTeam)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var actorTeam = await SeedTeamAsync($"Actor Dept Team {role}-{ownTeam}-delete", department: "Actor Dept");
        var actor = await SeedEngineerAsync($"sprint_delete_{role}_{ownTeam}@pulse.io", role);
        await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);

        var strangerTeam = await SeedTeamAsync($"Stranger Dept Team {role}-{ownTeam}-delete", department: "Stranger Dept");
        var sprintTeam = ownTeam ? actorTeam : strangerTeam;
        var sprint = await SeedSprintAsync(sprintTeam.Id, $"Sprint Delete Parity {role}-{ownTeam}");

        var handler = new Pulse.Application.Sprints.Commands.DeleteSprintHandler(
            sp.GetRequiredService<ISprintRepository>(),
            sp.GetRequiredService<IAuditLogRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new Pulse.Application.Sprints.Commands.DeleteSprintCommand(
            sprint.Id, actor.Id, null, role), default);
        return result.IsSuccess;
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string permissionKey, string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = @key and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("key", permissionKey);
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
