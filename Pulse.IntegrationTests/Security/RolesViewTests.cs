using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.RoleManagement;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Domain.Engineers;
using Pulse.Domain.Organizations;
using Pulse.Domain.RoleManagement;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Security;

[Collection("Integration")]
public class RolesViewTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public RolesViewTests(PulseWebApplicationFactory factory) : base(factory) { }

    private async Task<List<T>> GetListAsync<T>(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<List<T>>>(JsonOpts))!.Data!;
    }

    [Fact]
    public async Task Lists_roles_with_grants_and_the_holders_behind_each_count_including_a_second_role()
    {
        var viewer = await SeedEngineerAsync("rolesview_pmo@pulse.io", Roles.HeadOfPmo);
        var second = await SeedEngineerAsync("rolesview_second@pulse.io", Roles.Engineer);
        using (var scope = Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IRoleAssignmentSync>()
                .EnsureAssignedAsync(second.Id, Organization.DefaultId, Roles.HR, assignedById: null);
        var client = await AuthenticatedClientAsync(viewer.Email);

        var roles = await GetListAsync<RoleDto>(client, "/api/v1/roles");
        var hr = roles.Single(r => r.Name == Roles.HR);
        var holders = await GetListAsync<RoleHolderDto>(client, $"/api/v1/roles/{hr.Id}/holders");

        roles.Single(r => r.Name == Roles.HeadOfPmo).Permissions.Should()
            .Contain(p => p.PermissionKey == "roles.view" && p.Scope == "Organisation");
        holders.Should().ContainSingle(h => h.Id == second.Id && h.Email == second.Email);
        hr.HolderCount.Should().Be(holders.Count);
    }

    [Fact]
    public async Task Is_forbidden_without_roles_view()
    {
        var engineer = await SeedEngineerAsync("rolesview_noaccess@pulse.io", Roles.Engineer);

        var response = await (await AuthenticatedClientAsync(engineer.Email)).GetAsync("/api/v1/roles");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Another_organizations_role_is_neither_listed_nor_readable()
    {
        var viewer = await SeedEngineerAsync("rolesview_tenant@pulse.io", Roles.HeadOfPmo);
        Guid foreignRoleId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            var organization = Organization.Create("Roles View Other Org", "roles-view-other");
            var role = Role.Create("Foreign role", organization.Id);
            db.Organizations.Add(organization);
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            foreignRoleId = role.Id;
        }
        var client = await AuthenticatedClientAsync(viewer.Email);

        var roles = await GetListAsync<RoleDto>(client, "/api/v1/roles");
        var response = await client.GetAsync($"/api/v1/roles/{foreignRoleId}/holders");

        roles.Should().NotContain(r => r.Id == foreignRoleId);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
