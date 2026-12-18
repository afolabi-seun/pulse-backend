using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2, ProjectAccessPolicy batch 2: EpicsController's Create/Update/Delete cut over
/// from RequiresCapability(ProductManagerOrAbove) to resolved "epics.manage" permission+scope,
/// reusing CanAccessProjectAsync's Scope-accepting overload (no new policy method — same reuse
/// pattern as projects.edit, since epics.manage shares the identical GlobalRoles/DepartmentHeadRoles
/// classification). Needed no seed correction — confirmed against the real handlers before cutting
/// over, same discipline as every other batch.
/// </summary>
[Collection("Integration")]
public class EpicsManageRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public EpicsManageRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] EpicsManageReachable =
        [Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProductManager, Roles.ProjectManager,
         Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    public static IEnumerable<object[]> AllStarterRoles() => Roles.All.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Create_epic_agrees_with_the_old_ProductManagerOrAbove_capability(string role)
    {
        var project = await SeedProjectAsync($"Epic Project {Guid.NewGuid():N}");
        var email = $"epm_create_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.PostAsJsonAsync("/api/v1/epics", new { title = "Epic 1", projectId = project.Id });
        var shouldAllow = EpicsManageReachable.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.Created : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in GlobalRoles ∪ DepartmentHeadRoles");
    }

    [Fact]
    public async Task Epics_manage_seed_matches_exactly_GlobalRoles_and_DepartmentHeadRoles()
    {
        var organisationRoles = await SeededRolesAsync("epics.manage", "Organisation");
        var departmentRoles = await SeededRolesAsync("epics.manage", "Department");

        organisationRoles.Should().BeEquivalentTo(new[] { Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProductManager, Roles.ProjectManager });
        departmentRoles.Should().BeEquivalentTo(new[]
            { Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps });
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
