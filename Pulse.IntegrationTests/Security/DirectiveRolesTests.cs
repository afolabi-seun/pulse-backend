using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Security;

/// <summary>Leadership and Operating Executive read what Executive reads, and write nothing.</summary>
[Collection("Integration")]
public class DirectiveRolesTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public DirectiveRolesTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Theory]
    [InlineData(Roles.Leadership)]
    [InlineData(Roles.OperatingExecutive)]
    public async Task Head_of_pmo_can_give_the_role_and_its_holder_reads_org_wide_but_cannot_write(string role)
    {
        var pmo = await SeedEngineerAsync($"dr_pmo_{role}@pulse.io", Roles.HeadOfPmo);
        var someone = await SeedEngineerAsync($"dr_someone_{role}@pulse.io", Roles.Engineer);
        var target = await SeedEngineerAsync($"dr_target_{role}@pulse.io", Roles.Engineer);

        var give = await (await AuthenticatedClientAsync(pmo.Email))
            .PostAsJsonAsync($"/api/v1/users/{target.Id}/roles", new { role });
        give.StatusCode.Should().Be(HttpStatusCode.OK);

        var client = await AuthenticatedClientAsync(target.Email);
        (await client.GetAsync($"/api/v1/engineers/{someone.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/v1/reports/leadership")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/v1/teams", new { name = $"Not allowed {role}" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
