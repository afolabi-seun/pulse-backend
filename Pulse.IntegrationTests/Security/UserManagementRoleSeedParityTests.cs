using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2 (RB-20) wave 1: UsersController's Create/Update/Delete/ResendInvite/CheckEmails
/// cut over from inline Roles.UserManagementGlobalRoles/CreatableByDeptHead checks to resolved
/// "users.manage" permission+scope (UserManagementScope). Unlike teams.create/edit, this one needed
/// NO seed correction — Phase 1's Cadence-copied data already matched Pulse's real
/// UserManagementGlobalRoles/CreatableByDeptHead role sets exactly (both codebases share this
/// mechanism's name and shape, confirmed by reading Pulse's own Engineer.cs before cutover). Proves
/// the new gate reaches exactly the same roles/role-eligibility the old inline checks did.
/// </summary>
[Collection("Integration")]
public class UserManagementRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public UserManagementRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    // role -> a role it may create, or null if it has no users.manage access at all.
    public static TheoryData<string, string?> CreateUserCases => new()
    {
        // Org-wide callers may create any role. product_manager is one no department head but their
        // own could create, and it isn't sensitive (sensitive roles can't be created directly).
        { Roles.HeadOfPmo, Roles.ProductManager },
        { Roles.ProjectManager, Roles.ProductManager },
        { Roles.HeadOfProduct, Roles.ProductManager },
        { Roles.HeadOfRnD, Roles.Engineer },
        { Roles.HeadOfFunctional, Roles.Engineer },
        { Roles.HeadOfCoreBanking, Roles.Engineer },
        { Roles.HeadOfInfraDevOps, Roles.Engineer },
        { Roles.ProductManager, Roles.Engineer },
        { Roles.HeadOfDesign, Roles.Designer },
        { Roles.Engineer, null },
        { Roles.Designer, null },
        { Roles.TeamLead, null },
        { Roles.Executive, null },
        { Roles.HR, null },
        { Roles.Accountant, null },
    };

    [Theory]
    [MemberData(nameof(CreateUserCases))]
    public async Task Create_user_agrees_with_the_old_inline_role_eligibility_check(string callerRole, string? creatableRole)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var caller = await SeedEngineerAsync($"ump_caller_{suffix}@pulse.io", callerRole);
        var team = await SeedTeamAsync($"UMP Team {suffix}", department: $"UMP Dept {suffix}");
        await AssignEngineerToTeamAsync(caller.Id, team.Id);
        var client = await AuthenticatedClientAsync($"ump_caller_{suffix}@pulse.io");

        var response = await client.PostAsJsonAsync("/api/v1/users", new
        {
            name = "New Hire", email = $"ump_new_{suffix}@pulse.io", role = creatableRole ?? Roles.Engineer,
            baselinePoints = 10, baselineCycleDays = 14, teamId = team.Id,
        });

        response.StatusCode.Should().Be(creatableRole is not null ? HttpStatusCode.Created : HttpStatusCode.Forbidden,
            $"role '{callerRole}' {(creatableRole is not null ? $"should be able to create a {creatableRole}" : "has no users.manage access")}");
    }

    [Theory]
    [InlineData(Roles.HeadOfRnD, Roles.HeadOfPmo)] // HeadOfRnD may create Engineer/TeamLead, never a head role
    public async Task A_department_head_cannot_create_a_role_outside_their_eligible_set(string callerRole, string disallowedRole)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await SeedEngineerAsync($"ump_restricted_{suffix}@pulse.io", callerRole);
        var client = await AuthenticatedClientAsync($"ump_restricted_{suffix}@pulse.io");
        var team = await SeedTeamAsync($"UMP Restricted Team {suffix}");

        var response = await client.PostAsJsonAsync("/api/v1/users", new
        {
            name = "Nope", email = $"ump_nope_{suffix}@pulse.io", role = disallowedRole,
            baselinePoints = 10, baselineCycleDays = 14, teamId = team.Id,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            $"'{callerRole}' may only create {string.Join("/", Roles.CreatableByDeptHead(callerRole))}, never '{disallowedRole}'");
    }

    [Fact]
    public async Task Users_manage_seed_matches_exactly_UserManagementGlobalRoles_and_CreatableByDeptHead_callers()
    {
        var organisationRoles = await SeededRolesAsync("users.manage", "Organisation");
        var departmentRoles = await SeededRolesAsync("users.manage", "Department");

        organisationRoles.Should().BeEquivalentTo(Roles.UserManagementGlobalRoles);
        departmentRoles.Should().BeEquivalentTo(new[]
        {
            Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional,
            Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps, Roles.ProductManager,
        });
    }

    [Fact]
    public async Task Import_users_seed_matches_exactly_the_old_AnyHead_capability()
    {
        var organisationRoles = await SeededRolesAsync("import.users", "Organisation");
        var departmentRoles = await SeededRolesAsync("import.users", "Department");

        // AnyHead = all 7 department heads; head_of_pmo/head_of_product are org-wide within that set,
        // the other 5 are department-confined — project_manager/product_manager hold neither (AnyHead
        // excludes them, unlike PmOrAbove).
        organisationRoles.Should().BeEquivalentTo(new[] { Roles.HeadOfPmo, Roles.HeadOfProduct });
        departmentRoles.Should().BeEquivalentTo(new[]
        {
            Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional,
            Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
        });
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
