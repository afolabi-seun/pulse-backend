using Pulse.Application.Directives.Queries;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Auth;
using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Departments;
using Pulse.Application.Directives;
using Pulse.Domain.Departments;
using Pulse.Domain.Organizations;
using Pulse.Domain.Directives;
using Pulse.Domain.Engineers;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Directives;

[Collection("Integration")]
public class DirectivesTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public DirectivesTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task Leadership_creates_a_directive_for_the_Operating_Executive_who_accepts_starts_and_finishes_it()
    {
        var leader = await SeedEngineerAsync("directive_leader1@pulse.io", Roles.Leadership);
        var opExec = await SeedEngineerAsync("directive_opexec1@pulse.io", Roles.OperatingExecutive);
        var leaderClient = await AuthenticatedClientAsync("directive_leader1@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("directive_opexec1@pulse.io");

        var created = await leaderClient.PostAsJsonAsync("/api/v1/directives", new
        {
            title = "Expand into new market",
            description = "Scope the opportunity",
            assigneeEngineerId = opExec.Id,
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "High",
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var directive = (await created.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;
        directive.Status.Should().Be("Assigned");
        directive.AssignedToEngineerId.Should().Be(opExec.Id);

        var accept = await opExecClient.PostAsync($"/api/v1/directives/{directive.Id}/accept", null);
        accept.StatusCode.Should().Be(HttpStatusCode.OK);

        var start = await opExecClient.PostAsync($"/api/v1/directives/{directive.Id}/start", null);
        start.StatusCode.Should().Be(HttpStatusCode.OK);

        var done = await opExecClient.PostAsync($"/api/v1/directives/{directive.Id}/done", null);
        done.StatusCode.Should().Be(HttpStatusCode.OK);
        var doneDto = (await done.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;
        doneDto.Status.Should().Be("Done");

        var get = await leaderClient.GetAsync($"/api/v1/directives/{directive.Id}");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail = (await get.Content.ReadFromJsonAsync<ApiResponse<DirectiveDetailDto>>(JsonOpts))!.Data!;
        detail.History.Should().Contain(h => h.Field == "status" && h.NewValue == "Done");
    }

    [Fact]
    public async Task Only_Leadership_and_Operating_Executive_can_create_a_directive()
    {
        var head = await SeedEngineerAsync("directive_notleader@pulse.io", Roles.HeadOfRnD);
        var client = await AuthenticatedClientAsync("directive_notleader@pulse.io");

        var response = await client.PostAsJsonAsync("/api/v1/directives", new
        {
            title = "Should not work",
            assigneeEngineerId = Guid.NewGuid(),
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7),
            priority = "Low",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Operating_Executive_assigns_a_directive_to_two_departments_each_head_sees_only_their_own_copy()
    {
        var pmo = await SeedEngineerAsync("directive_pmo1@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("directive_opexec2@pulse.io", Roles.OperatingExecutive);
        var head1 = await SeedEngineerAsync("directive_head1@pulse.io", Roles.HeadOfRnD);
        var head2 = await SeedEngineerAsync("directive_head2@pulse.io", Roles.HeadOfDesign);
        var pmoClient = await AuthenticatedClientAsync("directive_pmo1@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("directive_opexec2@pulse.io");
        var head1Client = await AuthenticatedClientAsync("directive_head1@pulse.io");
        var head2Client = await AuthenticatedClientAsync("directive_head2@pulse.io");

        var dept1Resp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Directive Dept One", headId = head1.Id });
        var dept1 = (await dept1Resp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;
        var dept2Resp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Directive Dept Two", headId = head2.Id });
        var dept2 = (await dept2Resp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        var assign = await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "Roll out new process",
            departmentIds = new[] { dept1.Id, dept2.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "Medium",
        });
        assign.StatusCode.Should().Be(HttpStatusCode.Created);
        var copies = (await assign.Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data!;
        copies.Should().HaveCount(2);
        copies.Select(c => c.DepartmentAssignmentBatchId).Distinct().Should().HaveCount(1);

        var head1List = await head1Client.GetAsync("/api/v1/directives");
        var head1Directives = (await head1List.Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data!;
        head1Directives.Should().ContainSingle(d => d.AssignedToDepartmentId == dept1.Id);
        head1Directives.Should().NotContain(d => d.AssignedToDepartmentId == dept2.Id);

        var head2List = await head2Client.GetAsync("/api/v1/directives");
        var head2Directives = (await head2List.Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data!;
        head2Directives.Should().ContainSingle(d => d.AssignedToDepartmentId == dept2.Id);
        head2Directives.Should().NotContain(d => d.AssignedToDepartmentId == dept1.Id);
    }

    [Fact]
    public async Task Assigning_to_a_department_with_no_head_fails()
    {
        var pmo = await SeedEngineerAsync("directive_pmo2@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("directive_opexec3@pulse.io", Roles.OperatingExecutive);
        var pmoClient = await AuthenticatedClientAsync("directive_pmo2@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("directive_opexec3@pulse.io");

        var deptResp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Headless Dept" });
        var dept = (await deptResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        var assign = await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "Should fail",
            departmentIds = new[] { dept.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7),
            priority = "Low",
        });

        assign.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Engineer_cannot_list_or_get_any_directive()
    {
        var leader = await SeedEngineerAsync("directive_leader2@pulse.io", Roles.Leadership);
        var opExec = await SeedEngineerAsync("directive_opexec4@pulse.io", Roles.OperatingExecutive);
        var leaderClient = await AuthenticatedClientAsync("directive_leader2@pulse.io");

        var created = await leaderClient.PostAsJsonAsync("/api/v1/directives", new
        {
            title = "Not for engineers",
            assigneeEngineerId = opExec.Id,
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7),
            priority = "Low",
        });
        var directive = (await created.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;

        var engineer = await SeedEngineerAsync("directive_engineer1@pulse.io", Roles.Engineer);
        var engineerClient = await AuthenticatedClientAsync("directive_engineer1@pulse.io");

        var list = await engineerClient.GetAsync("/api/v1/directives");
        list.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var get = await engineerClient.GetAsync($"/api/v1/directives/{directive.Id}");
        get.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Only_the_assigner_can_edit_reassign_or_cancel_a_directive()
    {
        var leader = await SeedEngineerAsync("directive_leader3@pulse.io", Roles.Leadership);
        var opExec = await SeedEngineerAsync("directive_opexec5@pulse.io", Roles.OperatingExecutive);
        var leaderClient = await AuthenticatedClientAsync("directive_leader3@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("directive_opexec5@pulse.io");

        var created = await leaderClient.PostAsJsonAsync("/api/v1/directives", new
        {
            title = "Original title",
            assigneeEngineerId = opExec.Id,
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7),
            priority = "Low",
        });
        var directive = (await created.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;

        var editByAssignee = await opExecClient.PatchAsJsonAsync($"/api/v1/directives/{directive.Id}", new
        {
            title = "Hijacked title",
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14),
            priority = "High",
        });
        editByAssignee.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var cancelByAssignee = await opExecClient.PostAsync($"/api/v1/directives/{directive.Id}/cancel", null);
        cancelByAssignee.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var editByAssigner = await leaderClient.PatchAsJsonAsync($"/api/v1/directives/{directive.Id}", new
        {
            title = "Updated by assigner",
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14),
            priority = "High",
        });
        editByAssigner.StatusCode.Should().Be(HttpStatusCode.OK);
        var edited = (await editByAssigner.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;
        edited.Title.Should().Be("Updated by assigner");
    }

    [Fact]
    public async Task Clarification_round_trip_returns_the_directive_to_Assigned()
    {
        var leader = await SeedEngineerAsync("directive_leader4@pulse.io", Roles.Leadership);
        var opExec = await SeedEngineerAsync("directive_opexec6@pulse.io", Roles.OperatingExecutive);
        var leaderClient = await AuthenticatedClientAsync("directive_leader4@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("directive_opexec6@pulse.io");

        var created = await leaderClient.PostAsJsonAsync("/api/v1/directives", new
        {
            title = "Ambiguous scope",
            assigneeEngineerId = opExec.Id,
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7),
            priority = "Medium",
        });
        var directive = (await created.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;

        var clarify = await opExecClient.PostAsJsonAsync($"/api/v1/directives/{directive.Id}/request-clarification", new { note = "What's the budget?" });
        clarify.StatusCode.Should().Be(HttpStatusCode.OK);
        var clarified = (await clarify.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;
        clarified.Status.Should().Be("NeedsClarification");

        var answer = await leaderClient.PostAsJsonAsync($"/api/v1/directives/{directive.Id}/answer-clarification", new { answer = "$50k" });
        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        var answered = (await answer.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;
        answered.Status.Should().Be("Assigned");
        answered.ClarificationNote.Should().BeNull();
    }

    [Fact]
    public async Task Reopen_fails_once_the_7_day_window_has_passed()
    {
        var leader = await SeedEngineerAsync("directive_leader5@pulse.io", Roles.Leadership);
        var opExec = await SeedEngineerAsync("directive_opexec7@pulse.io", Roles.OperatingExecutive);
        var leaderClient = await AuthenticatedClientAsync("directive_leader5@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("directive_opexec7@pulse.io");

        var created = await leaderClient.PostAsJsonAsync("/api/v1/directives", new
        {
            title = "Finished long ago",
            assigneeEngineerId = opExec.Id,
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7),
            priority = "Low",
        });
        var directive = (await created.Content.ReadFromJsonAsync<ApiResponse<DirectiveDto>>(JsonOpts))!.Data!;

        await opExecClient.PostAsync($"/api/v1/directives/{directive.Id}/accept", null);
        await opExecClient.PostAsync($"/api/v1/directives/{directive.Id}/done", null);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"update directives set done_at = {DateTime.UtcNow.AddDays(-10)} where id = {directive.Id}");
        }

        var reopen = await leaderClient.PostAsync($"/api/v1/directives/{directive.Id}/reopen", null);
        reopen.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Deactivating_a_department_with_an_open_directive_is_blocked()
    {
        var pmo = await SeedEngineerAsync("directive_pmo3@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("directive_opexec8@pulse.io", Roles.OperatingExecutive);
        var head = await SeedEngineerAsync("directive_head3@pulse.io", Roles.HeadOfFunctional);
        var pmoClient = await AuthenticatedClientAsync("directive_pmo3@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("directive_opexec8@pulse.io");

        var deptResp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Open Directive Dept", headId = head.Id });
        var dept = (await deptResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "Still open",
            departmentIds = new[] { dept.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "Medium",
        });

        var deactivate = await pmoClient.PatchAsJsonAsync($"/api/v1/departments/{dept.Id}", new { deactivate = true });
        deactivate.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Another_organization_can_neither_be_assigned_to_nor_see_a_directive()
    {
        var leader = await SeedEngineerAsync("directive_tenant_leader@pulse.io", Roles.Leadership);
        var opExec = await SeedEngineerAsync("directive_tenant_opexec@pulse.io", Roles.OperatingExecutive);
        Guid foreignerId, foreignDepartmentId, foreignDirectiveId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            var organization = Organization.Create("Directive Other Org", "directive-other");
            var foreigner = Engineer.Create("Foreign Leader", "directive_foreign@pulse.io", "hash", Roles.Leadership, 20, 14);
            db.Organizations.Add(organization);
            db.Entry(foreigner).Property(e => e.OrganizationId).CurrentValue = organization.Id;
            db.Engineers.Add(foreigner);
            var department = Department.Create("Foreign Dept", organization.Id);
            db.Departments.Add(department);
            var directive = Directive.Create("Foreign directive", null, null, foreigner.Id, foreigner.Id,
                DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5), DirectivePriority.Low);
            db.Entry(directive).Property(d => d.OrganizationId).CurrentValue = organization.Id;
            db.Directives.Add(directive);
            await db.SaveChangesAsync();
            (foreignerId, foreignDepartmentId, foreignDirectiveId) = (foreigner.Id, department.Id, directive.Id);
        }
        var leaderClient = await AuthenticatedClientAsync(leader.Email);
        var opExecClient = await AuthenticatedClientAsync(opExec.Email);
        var due = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);

        (await leaderClient.PostAsJsonAsync("/api/v1/directives",
            new { title = "Across orgs", assigneeEngineerId = foreignerId, dueDate = due, priority = "Low" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await opExecClient.PostAsJsonAsync("/api/v1/directives/departments",
            new { title = "Across orgs", departmentIds = new[] { foreignDepartmentId }, dueDate = due, priority = "Low" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await leaderClient.GetAsync($"/api/v1/directives/{foreignDirectiveId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await leaderClient.PostAsync($"/api/v1/directives/{foreignDirectiveId}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var list = (await (await leaderClient.GetAsync("/api/v1/directives"))
            .Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data!;
        list.Should().NotContain(d => d.Id == foreignDirectiveId);
    }

    [Fact]
    public async Task Executive_has_no_access_to_directives()
    {
        var executive = await SeedEngineerAsync("directive_executive@pulse.io", Roles.Executive);
        var client = await AuthenticatedClientAsync(executive.Email);

        (await client.GetAsync("/api/v1/directives")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Someone_holding_leadership_as_a_second_role_can_be_picked_assigned_and_open_directives()
    {
        await SeedEngineerAsync("dir_2hats_assigner@pulse.io", Roles.OperatingExecutive);
        var target = await SeedEngineerAsync("dir_2hats_target@pulse.io", Roles.Engineer);
        using (var scope = Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IRoleAssignmentSync>()
                .EnsureAssignedAsync(target.Id, target.OrganizationId, Roles.Leadership, assignedById: null);
        var client = await AuthenticatedClientAsync("dir_2hats_assigner@pulse.io");

        var assignees = (await (await client.GetAsync("/api/v1/directives/assignees"))
            .Content.ReadFromJsonAsync<ApiResponse<List<DirectiveAssigneeDto>>>(JsonOpts))!.Data!;
        assignees.Should().Contain(a => a.Id == target.Id);

        var created = await client.PostAsJsonAsync("/api/v1/directives", new
        {
            title = "Second role",
            assigneeEngineerId = target.Id,
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "Medium",
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var targetClient = await AuthenticatedClientAsync("dir_2hats_target@pulse.io");
        var me = (await (await targetClient.GetAsync("/api/v1/auth/me"))
            .Content.ReadFromJsonAsync<ApiResponse<AuthUserDto>>(JsonOpts))!.Data!;
        me.Capabilities.Should().Contain(CapabilityRegistry.DirectivesAccess)
            .And.NotContain(CapabilityRegistry.DirectivesAssignDepartments);
    }
}
