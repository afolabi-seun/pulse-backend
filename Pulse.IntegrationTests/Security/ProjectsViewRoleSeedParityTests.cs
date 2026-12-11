using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Projects.Queries;
using Pulse.Domain.Engineers;
using Pulse.Domain.Projects;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// Parity proof for projects.view's seed (already existing in Pulse's Phase 1 snapshot, no migration
/// needed for this batch). A project wholly unrelated to the actor (owned by a different team, no
/// membership, no assigned task) isolates the access check.
///
/// Like tasks.comment, Executive/HR/Accountant are deliberately NOT seeded — GetProjectHandler's
/// IsOrgReadOnlyViewer bypass is checked before CanAccessProjectAsync, so it's truly unconditional
/// (including for someone else's personal project), which Organisation scope alone wouldn't replicate.
/// This file proves both halves side by side: the four GlobalRoles succeed and are seeded; Executive/HR/
/// Accountant succeed via their own bypass (on both an ordinary project AND someone else's personal
/// project) and are confirmed absent from the seed; TeamLead and the five remaining department heads
/// succeed only against their own realm's project (led-team-owned for TeamLead, same-department for the
/// heads) and are seeded at Team/Department scope accordingly.
/// </summary>
[Collection("Integration")]
public class ProjectsViewRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public ProjectsViewRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] GlobalRoles =
        [Roles.ProductManager, Roles.ProjectManager, Roles.HeadOfPmo, Roles.HeadOfProduct];

    [Theory]
    [MemberData(nameof(GlobalRolesData))]
    public async Task A_GlobalRoles_member_can_view_an_unrelated_project(string role)
    {
        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");
        var project = await SeedProjectAsync($"View Parity Project {role}", ownerTeamId: strangerTeam.Id);
        var actor = await SeedEngineerAsync($"parity_global_{role}@pulse.io", role);

        (await ViewSucceedsAsync(project.Id, actor.Id, role)).Should().BeTrue($"role '{role}' is in ProjectAccessPolicy.GlobalRoles");
    }

    public static IEnumerable<object[]> GlobalRolesData() => GlobalRoles.Select(r => new object[] { r });

    [Fact]
    public async Task Role_permissions_seeds_Organisation_for_exactly_the_four_GlobalRoles()
    {
        var seededRoles = await RolesGrantedOrganisationScopeAsync();
        seededRoles.Should().BeEquivalentTo(GlobalRoles,
            "role_permissions' projects.view seed must be exactly ProjectAccessPolicy.GlobalRoles — Executive/HR/Accountant are deliberately excluded");
    }

    [Theory]
    [InlineData(Roles.Executive)]
    [InlineData(Roles.HR)]
    [InlineData(Roles.Accountant)]
    public async Task An_org_read_only_viewer_can_view_an_unrelated_project_via_its_own_bypass_but_is_not_seeded(string role)
    {
        var strangerTeam = await SeedTeamAsync($"Stranger Team ord-{role}", department: "Stranger Dept");
        var project = await SeedProjectAsync($"View Parity Project ord-{role}", ownerTeamId: strangerTeam.Id);
        var actor = await SeedEngineerAsync($"parity_orov_{role}@pulse.io", role);

        (await ViewSucceedsAsync(project.Id, actor.Id, role)).Should().BeTrue(
            $"role '{role}' views via IsOrgReadOnlyViewer's own unconditional bypass, never via role_permissions");

        var seededRoles = await RolesGrantedOrganisationScopeAsync();
        seededRoles.Should().NotContain(role);
    }

    [Theory]
    [InlineData(Roles.Executive)]
    [InlineData(Roles.HR)]
    [InlineData(Roles.Accountant)]
    public async Task An_org_read_only_viewer_can_view_someone_elses_personal_project_via_its_own_bypass(string role)
    {
        // The exact scenario a flat Organisation seed could NOT replicate: CanAccessProjectAsync
        // would block any non-owner from a personal project, even at Organisation scope — but the
        // real handler's bypass is checked first and never calls CanAccessProjectAsync at all.
        var owner = await SeedEngineerAsync($"parity_owner_{role}@pulse.io", Roles.Engineer);
        var personalProject = await SeedPersonalProjectAsync(owner.Id, owner.Name, $"P{role}");
        var actor = await SeedEngineerAsync($"parity_personal_{role}@pulse.io", role);

        (await ViewSucceedsAsync(personalProject.Id, actor.Id, role)).Should().BeTrue(
            $"role '{role}' sees even someone else's personal project today, via the unconditional bypass");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'projects.view' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    private static readonly string[] DepartmentHeadRoles =
    [
        Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    [Fact]
    public async Task Role_permissions_grants_scopes_for_TeamLead_and_department_heads_that_exactly_match_what_the_handler_restricts()
    {
        var teamRoles = new HashSet<string>();
        var departmentRoles = new HashSet<string>();
        foreach (var role in new[] { Roles.TeamLead }.Concat(DepartmentHeadRoles))
        {
            var (viewsOwn, viewsStranger) = await RestrictedVisibilityAsync(role);
            viewsOwn.Should().BeTrue($"role '{role}' should always view its own realm's project");
            viewsStranger.Should().BeFalse($"role '{role}' should never view a wholly unrelated project");
            if (role == Roles.TeamLead)
                teamRoles.Add(role);
            else
                departmentRoles.Add(role);
        }

        var seededTeamRoles = await RolesGrantedScopeAsync("Team");
        var seededDepartmentRoles = await RolesGrantedScopeAsync("Department");

        seededTeamRoles.Should().BeEquivalentTo(teamRoles, "only TeamLead is seeded at Team scope for projects.view");
        seededDepartmentRoles.Should().BeEquivalentTo(departmentRoles, "the five remaining department heads are seeded at Department scope for projects.view");
    }

    /// <summary>Returns (views its own realm's project, views a wholly unrelated one). TeamLead's own
    /// realm is a project owned by its REAL led team; a department head's is a project owned by another
    /// team in its own department.</summary>
    private async Task<(bool ViewsOwn, bool ViewsStranger)> RestrictedVisibilityAsync(string role)
    {
        Engineer actor;
        Project ownRealmProject;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_restricted_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Led Team {role}", teamLeadId: actor.Id, department: "Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownRealmProject = await SeedProjectAsync($"View Parity Own Project {role}", ownerTeamId: ledTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_restricted_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Own Dept Team {role}", department: "Actor Dept");
            ownRealmProject = await SeedProjectAsync($"View Parity Own Project {role}", ownerTeamId: ownDeptTeam.Id);
        }

        var strangerTeam = await SeedTeamAsync($"Stranger Team restricted-{role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"View Parity Stranger Project {role}", ownerTeamId: strangerTeam.Id);

        var ownResult = await ViewSucceedsAsync(ownRealmProject.Id, actor.Id, role);
        var strangerResult = await ViewSucceedsAsync(strangerProject.Id, actor.Id, role);
        return (ownResult, strangerResult);
    }

    private async Task<Project> SeedPersonalProjectAsync(Guid ownerId, string ownerName, string codeSeed)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        var code = "P" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        var project = Project.CreatePersonal(ownerId, ownerName, code);
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project;
    }

    private async Task<bool> ViewSucceedsAsync(Guid projectId, Guid actorId, string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var handler = new GetProjectHandler(
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new GetProjectQuery(projectId, actorId, role), default);
        return result.IsSuccess;
    }

    private async Task<HashSet<string>> RolesGrantedOrganisationScopeAsync()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'projects.view' and rp.scope = 'Organisation'
            """;
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'projects.view' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
