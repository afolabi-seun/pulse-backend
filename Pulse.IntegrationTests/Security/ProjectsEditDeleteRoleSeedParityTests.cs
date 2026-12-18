using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2 (RB-20), ProjectAccessPolicy batch 1/N: ProjectsController.UpdateProject/
/// DeleteProject cut over from RequiresCapability(PmOrAbove)/RequiresCapability(ProjectDeleterOrAbove)
/// to resolved permission+scope, consumed by a new Scope-accepting CanAccessProjectAsync overload
/// added alongside the existing role-based one (same incremental-overload pattern Cadence used for
/// its own ProjectAccessPolicy cutover). Needed NO seed correction — Pulse's GlobalRoles/
/// DepartmentHeadRoles classification already matched Cadence's projects.edit/projects.delete seed
/// data exactly, confirmed by reading the real ProjectAccessPolicy.CanAccessProjectAsync before
/// cutting over.
/// </summary>
[Collection("Integration")]
public class ProjectsEditDeleteRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public ProjectsEditDeleteRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    // GlobalRoles ∪ DepartmentHeadRoles — anyone else never reaches the handler's access check at all.
    private static readonly string[] ProjectsEditReachable =
        [Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProductManager, Roles.ProjectManager,
         Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    private static readonly string[] ProjectsDeleteReachable = [Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProjectManager];

    public static IEnumerable<object[]> AllStarterRoles() => Roles.All.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Update_project_agrees_with_the_old_PmOrAbove_capability(string role)
    {
        var project = await SeedProjectAsync($"UPD Project {Guid.NewGuid():N}");
        var email = $"ped_update_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.PatchAsJsonAsync($"/api/v1/projects/{project.Id}", new { name = "Renamed" });
        var shouldAllow = ProjectsEditReachable.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in GlobalRoles ∪ DepartmentHeadRoles");
    }

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Delete_project_agrees_with_the_old_ProjectDeleterOrAbove_capability(string role)
    {
        var project = await SeedProjectAsync($"DEL Project {Guid.NewGuid():N}");
        var email = $"ped_delete_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.DeleteAsync($"/api/v1/projects/{project.Id}");
        var shouldAllow = ProjectsDeleteReachable.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.NoContent : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in ProjectDeleterOrAbove");
    }

    [Fact]
    public async Task Projects_edit_seed_matches_exactly_GlobalRoles_and_DepartmentHeadRoles()
    {
        var organisationRoles = await SeededRolesAsync("projects.edit", "Organisation");
        var departmentRoles = await SeededRolesAsync("projects.edit", "Department");

        organisationRoles.Should().BeEquivalentTo(new[] { Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProductManager, Roles.ProjectManager });
        departmentRoles.Should().BeEquivalentTo(new[]
            { Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps });
    }

    [Fact]
    public async Task Projects_delete_seed_matches_exactly_the_old_ProjectDeleterOrAbove_capability()
    {
        var organisationRoles = await SeededRolesAsync("projects.delete", "Organisation");

        organisationRoles.Should().BeEquivalentTo(new[] { Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProjectManager });
    }

    private async Task<HashSet<string>> SeededRolesAsync(string permissionKey, string scope)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = @key and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("key", permissionKey);
        cmd.Parameters.AddWithValue("scope", scope);
        var result = new HashSet<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
