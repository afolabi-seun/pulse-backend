using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2 (RB-20) wave 1, part 2/2: FeedbackController.ListFeedback (feedback.read),
/// ProjectsController's follow endpoints (projects.follow), and TimeEntriesController's summary
/// endpoints (time.view) cut over from inline role-name checks / RequiresCapability to resolved
/// permission+scope. All three needed NO seed correction — Phase 1's Cadence-copied data already
/// matched Pulse's real FeedbackScope/ProjectFollow-bypass/TimeSummaryScope role buckets exactly
/// (confirmed by reading each real mechanism before cutting over). These tests prove the new gates
/// reach exactly the same roles the old mechanisms did.
/// </summary>
[Collection("Integration")]
public class Wave1RemainingRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public Wave1RemainingRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] FeedbackReadReachable =
        [Roles.HeadOfPmo, Roles.HeadOfRnD, Roles.HeadOfProduct, Roles.HeadOfDesign,
         Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps, Roles.HR];

    private static readonly string[] ProjectFollowReachable =
        [Roles.TeamLead, Roles.ProjectManager, Roles.ProductManager, Roles.HeadOfRnD, Roles.HeadOfProduct,
         Roles.HeadOfDesign, Roles.HeadOfPmo, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    private static readonly string[] TimeViewReachable =
        [Roles.TeamLead, Roles.ProductManager, Roles.ProjectManager, Roles.HeadOfRnD, Roles.HeadOfProduct,
         Roles.HeadOfDesign, Roles.HeadOfPmo, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
         Roles.Executive, Roles.HR, Roles.Accountant, Roles.Leadership, Roles.OperatingExecutive];

    public static IEnumerable<object[]> AllStarterRoles() => Roles.All.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task List_feedback_agrees_with_the_old_AnyHead_or_HrRead_capability(string role)
    {
        var email = $"w1_feedback_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.GetAsync("/api/v1/feedback");
        var shouldAllow = FeedbackReadReachable.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in AnyHead ∪ HrRead");
    }

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Follow_project_agrees_with_the_old_ProjectFollow_capability(string role)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var project = await SeedProjectAsync($"W1 Follow Project {suffix}");
        var email = $"w1_follow_{role}_{suffix}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.PostAsync($"/api/v1/projects/{project.Id}/follow", null);
        var shouldAllow = ProjectFollowReachable.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in ProjectFollow");
    }

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Get_time_summary_agrees_with_the_old_TeamLeadOrAbove_or_read_capabilities(string role)
    {
        var email = $"w1_timesum_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.GetAsync("/api/v1/time-entries/summary");
        var shouldAllow = TimeViewReachable.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in TeamLeadOrAbove ∪ ExecutiveRead ∪ HrRead ∪ AccountantRead");
    }

    [Fact]
    public async Task Feedback_read_seed_matches_exactly_AnyHead_and_HrRead()
    {
        var organisationRoles = await SeededRolesAsync("feedback.read", "Organisation");
        var departmentRoles = await SeededRolesAsync("feedback.read", "Department");

        organisationRoles.Should().BeEquivalentTo(new[] { Roles.HeadOfPmo, Roles.HR });
        departmentRoles.Should().BeEquivalentTo(new[]
        {
            Roles.HeadOfRnD, Roles.HeadOfProduct, Roles.HeadOfDesign,
            Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
        });
    }

    [Fact]
    public async Task Projects_follow_seed_matches_exactly_the_old_ProjectFollow_capability()
    {
        var organisationRoles = await SeededRolesAsync("projects.follow", "Organisation");
        var departmentRoles = await SeededRolesAsync("projects.follow", "Department");

        organisationRoles.Should().BeEquivalentTo(new[] { Roles.HeadOfPmo, Roles.HeadOfProduct, Roles.ProjectManager, Roles.ProductManager });
        departmentRoles.Should().BeEquivalentTo(new[]
        {
            Roles.TeamLead, Roles.HeadOfRnD, Roles.HeadOfDesign,
            Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
        });
    }

    [Fact]
    public async Task Time_view_seed_matches_exactly_the_old_TimeSummaryScope_buckets()
    {
        var organisationRoles = await SeededRolesAsync("time.view", "Organisation");
        var departmentRoles = await SeededRolesAsync("time.view", "Department");
        var teamRoles = await SeededRolesAsync("time.view", "Team");

        // "leadership"/"operating_executive" are Directives v2 roles — seeded (dormant) since Phase 1,
        // but no Pulse Engineer can hold them yet (that's a future Directives-port phase).
        organisationRoles.Should().BeEquivalentTo(new[]
            { Roles.HeadOfPmo, Roles.ProjectManager, Roles.HeadOfProduct, Roles.Executive, Roles.HR, Roles.Accountant, "leadership", "operating_executive" });
        departmentRoles.Should().BeEquivalentTo(new[]
            { Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps });
        teamRoles.Should().BeEquivalentTo(new[] { Roles.TeamLead, Roles.ProductManager });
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
