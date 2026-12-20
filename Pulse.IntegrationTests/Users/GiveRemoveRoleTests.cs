using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Users.Queries;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Users;

// RB-04/RB-05: a person can hold several roles at once, each independently given/removed through
// its own dedicated endpoint (replacing the old "change the one role via PATCH" path entirely).
[Collection("Integration")]
public class GiveRemoveRoleTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public GiveRemoveRoleTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task Giving_a_second_role_is_additive_and_both_show_up_as_held()
    {
        await SeedEngineerAsync("rb04_pmo@pulse.io", Roles.HeadOfPmo);
        var target = await SeedEngineerAsync("rb04_target@pulse.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync("rb04_pmo@pulse.io");

        var give = await client.PostAsJsonAsync($"/api/v1/users/{target.Id}/roles", new { role = Roles.TeamLead });
        give.StatusCode.Should().Be(HttpStatusCode.OK);

        var rolesResponse = await client.GetAsync($"/api/v1/users/{target.Id}/roles");
        var roles = (await rolesResponse.Content.ReadFromJsonAsync<ApiResponse<List<RoleAssignmentDto>>>(JsonOpts))!.Data!;

        roles.Should().HaveCount(2);
        roles.Should().Contain(r => r.Role == Roles.Engineer);
        roles.Should().Contain(r => r.Role == Roles.TeamLead);
    }

    [Fact]
    public async Task Removing_one_role_leaves_another_held_role_untouched()
    {
        await SeedEngineerAsync("rb04_remove_pmo@pulse.io", Roles.HeadOfPmo);
        var target = await SeedEngineerAsync("rb04_remove_target@pulse.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync("rb04_remove_pmo@pulse.io");
        await client.PostAsJsonAsync($"/api/v1/users/{target.Id}/roles", new { role = Roles.TeamLead });

        var remove = await client.DeleteAsync($"/api/v1/users/{target.Id}/roles/{Roles.TeamLead}");
        remove.StatusCode.Should().Be(HttpStatusCode.OK);

        var rolesResponse = await client.GetAsync($"/api/v1/users/{target.Id}/roles");
        var roles = (await rolesResponse.Content.ReadFromJsonAsync<ApiResponse<List<RoleAssignmentDto>>>(JsonOpts))!.Data!;
        roles.Should().ContainSingle(r => r.Role == Roles.Engineer);
    }

    [Fact]
    public async Task Removing_someones_only_role_is_refused()
    {
        await SeedEngineerAsync("rb04_onlyrole_pmo@pulse.io", Roles.HeadOfPmo);
        var target = await SeedEngineerAsync("rb04_onlyrole_target@pulse.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync("rb04_onlyrole_pmo@pulse.io");

        var response = await client.DeleteAsync($"/api/v1/users/{target.Id}/roles/{Roles.Engineer}");

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Giving_a_role_already_held_is_a_no_op_and_does_not_duplicate_it()
    {
        await SeedEngineerAsync("rb04_dup_pmo@pulse.io", Roles.HeadOfPmo);
        var target = await SeedEngineerAsync("rb04_dup_target@pulse.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync("rb04_dup_pmo@pulse.io");

        var response = await client.PostAsJsonAsync($"/api/v1/users/{target.Id}/roles", new { role = Roles.Engineer });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rolesResponse = await client.GetAsync($"/api/v1/users/{target.Id}/roles");
        var roles = (await rolesResponse.Content.ReadFromJsonAsync<ApiResponse<List<RoleAssignmentDto>>>(JsonOpts))!.Data!;
        roles.Should().ContainSingle();
    }

    [Fact]
    public async Task A_department_scoped_head_cannot_give_a_role_outside_their_allowed_set()
    {
        var team = await SeedTeamAsync("RB04 Scope Team", department: "RB04 Scope Dept");
        var head = await SeedEngineerAsync("rb04_scope_head@pulse.io", Roles.HeadOfFunctional);
        var target = await SeedEngineerAsync("rb04_scope_target@pulse.io", Roles.Engineer);
        await AssignEngineerToTeamAsync(head.Id, team.Id);
        await AssignEngineerToTeamAsync(target.Id, team.Id);
        var client = await AuthenticatedClientAsync("rb04_scope_head@pulse.io");

        var response = await client.PostAsJsonAsync($"/api/v1/users/{target.Id}/roles", new { role = Roles.HeadOfPmo });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_actor_cannot_give_themselves_a_role()
    {
        var pmo = await SeedEngineerAsync("rb04_self_pmo@pulse.io", Roles.HeadOfPmo);
        var client = await AuthenticatedClientAsync("rb04_self_pmo@pulse.io");

        var response = await client.PostAsJsonAsync($"/api/v1/users/{pmo.Id}/roles", new { role = Roles.ProjectManager });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
