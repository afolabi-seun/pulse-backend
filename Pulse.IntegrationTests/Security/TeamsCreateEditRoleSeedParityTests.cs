using System.Net;
using System.Net.Http.Json;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2 (RB-20) wave 1: TeamsController.CreateTeam/UpdateTeam cut over from
/// [RequiresCapability(TeamCreatorOrAbove)]/[RequiresCapability(PmoOnly)] to
/// [RequiresPermission("teams.create"/"teams.edit", Scope.Organisation)]. Unlike Cadence, Pulse's
/// real gate has no department-scoped tier at all — confirmed directly against CapabilityRegistry
/// before seeding (CorrectTeamsCreateEditPermissionSeed fixed Phase 1's Cadence-copied Department
/// rows, which Pulse's real code never granted). Proves the new permission-based gate reaches
/// exactly the same roles the old capability did, for every one of the 15 starter roles.
/// </summary>
[Collection("Integration")]
public class TeamsCreateEditRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TeamsCreateEditRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] TeamCreatorOrAbove =
        [Roles.HeadOfPmo, Roles.ProjectManager, Roles.HeadOfProduct, Roles.ProductManager];

    private static readonly string[] PmoOnly = [Roles.HeadOfPmo, Roles.ProjectManager];

    public static IEnumerable<object[]> AllStarterRoles() => Roles.All.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Create_team_agrees_with_the_old_TeamCreatorOrAbove_capability(string role)
    {
        var email = $"ttp_create_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.PostAsJsonAsync("/api/v1/teams", new { name = $"Parity Team {Guid.NewGuid():N}" });
        var shouldAllow = TeamCreatorOrAbove.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.Created : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in TeamCreatorOrAbove");
    }

    [Theory]
    [MemberData(nameof(AllStarterRoles))]
    public async Task Update_team_agrees_with_the_old_PmoOnly_capability(string role)
    {
        var pmo = await SeedEngineerAsync($"ttp_setup_{Guid.NewGuid():N}@pulse.io", Roles.HeadOfPmo);
        var pmoClient = await AuthenticatedClientAsync(pmo.Email);
        var created = await pmoClient.PostAsJsonAsync("/api/v1/teams", new { name = $"Parity Update Team {Guid.NewGuid():N}" });
        var teamId = (await created.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
            .GetProperty("data").GetProperty("id").GetGuid();

        var email = $"ttp_update_{role}_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email, role);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.PatchAsJsonAsync($"/api/v1/teams/{teamId}", new { name = $"Renamed {Guid.NewGuid():N}" });
        var shouldAllow = PmoOnly.Contains(role);

        response.StatusCode.Should().Be(shouldAllow ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            $"role '{role}' {(shouldAllow ? "is" : "is not")} in PmoOnly");
    }
}
