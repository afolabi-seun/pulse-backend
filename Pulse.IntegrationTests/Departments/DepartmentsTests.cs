using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Departments;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Departments;

[Collection("Integration")]
public class DepartmentsTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public DepartmentsTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task HeadOfPmo_can_create_list_get_and_update_a_department()
    {
        var pmo = await SeedEngineerAsync("dept_pmo@pulse.io", Roles.HeadOfPmo);
        var head = await SeedEngineerAsync("dept_head@pulse.io", Roles.HeadOfRnD);
        var client = await AuthenticatedClientAsync("dept_pmo@pulse.io");

        var created = await client.PostAsJsonAsync("/api/v1/departments", new { name = "Quantum Computing", headId = head.Id });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var department = (await created.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;
        department.Name.Should().Be("Quantum Computing");
        department.HeadId.Should().Be(head.Id);
        department.HeadName.Should().Be(head.Name);

        var listResp = await client.GetAsync("/api/v1/departments");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = (await listResp.Content.ReadFromJsonAsync<ApiResponse<List<DepartmentDto>>>(JsonOpts))!.Data!;
        list.Should().ContainSingle(d => d.Id == department.Id);

        var getResp = await client.GetAsync($"/api/v1/departments/{department.Id}");
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var updateResp = await client.PatchAsJsonAsync($"/api/v1/departments/{department.Id}", new { name = "Quantum Computing Group" });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await updateResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;
        updated.Name.Should().Be("Quantum Computing Group");
        updated.HeadId.Should().Be(head.Id, "renaming must not disturb the existing head");
    }

    [Fact]
    public async Task Creating_a_duplicate_name_returns_CONFLICT()
    {
        await SeedEngineerAsync("dept_pmo_dup@pulse.io", Roles.HeadOfPmo);
        var client = await AuthenticatedClientAsync("dept_pmo_dup@pulse.io");

        var first = await client.PostAsJsonAsync("/api/v1/departments", new { name = "Robotics" });
        first.StatusCode.Should().Be(HttpStatusCode.Created);

        var second = await client.PostAsJsonAsync("/api/v1/departments", new { name = "Robotics" });
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Setting_a_head_who_is_not_a_department_head_role_returns_VALIDATION_ERROR()
    {
        await SeedEngineerAsync("dept_pmo_badhead@pulse.io", Roles.HeadOfPmo);
        var engineer = await SeedEngineerAsync("dept_not_a_head@pulse.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync("dept_pmo_badhead@pulse.io");

        var response = await client.PostAsJsonAsync("/api/v1/departments", new { name = "Audio Engineering", headId = engineer.Id });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(Roles.ProjectManager)]
    [InlineData(Roles.HeadOfRnD)]
    [InlineData(Roles.TeamLead)]
    [InlineData(Roles.Engineer)]
    public async Task Every_other_role_is_forbidden_from_managing_departments(string role)
    {
        await SeedEngineerAsync($"dept_forbidden_{role}@pulse.io", role);
        var client = await AuthenticatedClientAsync($"dept_forbidden_{role}@pulse.io");

        var response = await client.PostAsJsonAsync("/api/v1/departments", new { name = $"Not allowed {role}" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"role '{role}' should not hold departments.manage");
    }

    [Theory]
    [InlineData(Roles.Leadership)]
    [InlineData(Roles.OperatingExecutive)]
    [InlineData(Roles.HeadOfRnD)]
    public async Task Directive_viewers_can_list_departments_but_not_change_them(string role)
    {
        await SeedEngineerAsync($"dept_reader_{role}@pulse.io", role);
        var client = await AuthenticatedClientAsync($"dept_reader_{role}@pulse.io");

        var list = await client.GetAsync("/api/v1/departments");
        list.StatusCode.Should().Be(HttpStatusCode.OK);

        var create = await client.PostAsJsonAsync("/api/v1/departments", new { name = $"Not allowed {role}" });
        create.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_role_that_sees_no_directives_cannot_list_departments()
    {
        await SeedEngineerAsync("dept_reader_engineer@pulse.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync("dept_reader_engineer@pulse.io");

        var response = await client.GetAsync("/api/v1/departments");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task HeadOfPmo_can_deactivate_and_reactivate_a_department()
    {
        await SeedEngineerAsync("dept_pmo_deact@pulse.io", Roles.HeadOfPmo);
        var client = await AuthenticatedClientAsync("dept_pmo_deact@pulse.io");
        var created = await client.PostAsJsonAsync("/api/v1/departments", new { name = "Deactivation Test" });
        var department = (await created.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        var deactivateResp = await client.PatchAsJsonAsync($"/api/v1/departments/{department.Id}", new { deactivate = true });
        deactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var deactivated = (await deactivateResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;
        deactivated.IsActive.Should().BeFalse();

        var reactivateResp = await client.PatchAsJsonAsync($"/api/v1/departments/{department.Id}", new { deactivate = false });
        reactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reactivated = (await reactivateResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;
        reactivated.IsActive.Should().BeTrue();
    }
}
