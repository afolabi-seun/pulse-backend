using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2, ProjectAccessPolicy batch 3: WikiController's CreatePage/UpdatePage
/// (wiki.edit) and GetPage's restricted-page check (wiki.view) cut over to resolved permission+
/// scope, reusing CanAccessProjectAsync's Scope-accepting overload. ListPages and DeletePage are
/// deliberately untouched — ListPages has no access check of its own beyond CanAccessProjectAsync
/// (same unconditional fallthrough either way), and DeletePage stays on its older
/// RequiresCapability(TeamLeadOrAbove) gate with no proven mapping yet, exactly mirroring how
/// Cadence scoped this same batch. Needed no seed correction — confirmed against the real
/// handlers before cutting over.
/// </summary>
[Collection("Integration")]
public class WikiEditViewRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public WikiEditViewRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] WikiEditReachable =
        [Roles.TeamLead, Roles.ProductManager, Roles.ProjectManager, Roles.HeadOfPmo, Roles.HeadOfProduct,
         Roles.HeadOfDesign, Roles.HeadOfRnD, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    public static IEnumerable<object[]> AllStarterRoles() => Roles.All.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Create_wiki_page_agrees_with_the_old_TeamLeadOrAbove_capability(string role)
    {
        var project = await SeedProjectAsync($"Wiki Project {Guid.NewGuid():N}");
        var email = $"wiki_create_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.PostAsJsonAsync($"/api/v1/projects/{project.Id}/wiki", new { title = "Page", content = "x" });
        var shouldAllow = WikiEditReachable.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.Created : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in the old TeamLeadOrAbove-gated wiki.edit mechanism");
    }

    [Fact]
    public async Task Wiki_edit_seed_matches_exactly_the_old_TeamLeadOrAbove_capability()
    {
        var organisationRoles = await SeededRolesAsync("wiki.edit", "Organisation");
        var departmentRoles = await SeededRolesAsync("wiki.edit", "Department");
        var teamRoles = await SeededRolesAsync("wiki.edit", "Team");

        organisationRoles.Should().BeEquivalentTo(new[] { Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProductManager, Roles.ProjectManager });
        departmentRoles.Should().BeEquivalentTo(new[]
            { Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps });
        teamRoles.Should().BeEquivalentTo(new[] { Roles.TeamLead });
    }

    [Fact]
    public async Task Wiki_view_seed_matches_the_same_shape_as_wiki_edit_plus_the_org_read_only_roles()
    {
        var organisationRoles = await SeededRolesAsync("wiki.view", "Organisation");
        var departmentRoles = await SeededRolesAsync("wiki.view", "Department");
        var teamRoles = await SeededRolesAsync("wiki.view", "Team");

        // "leadership"/"operating_executive" are Directives v2 roles — seeded (dormant) since Phase 1,
        // but no Pulse Engineer can hold them yet (that's a future Directives-port phase).
        organisationRoles.Should().BeEquivalentTo(new[]
        {
            Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProductManager, Roles.ProjectManager,
            Roles.Executive, Roles.HR, Roles.Accountant, "leadership", "operating_executive",
        });
        departmentRoles.Should().BeEquivalentTo(new[]
            { Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps });
        teamRoles.Should().BeEquivalentTo(new[] { Roles.TeamLead });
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
