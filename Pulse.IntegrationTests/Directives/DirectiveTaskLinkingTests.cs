using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Departments;
using Pulse.Application.Directives;
using Pulse.Application.Tasks;
using Pulse.Domain.Engineers;
using Pulse.Domain.Notifications;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Directives;

[Collection("Integration")]
public class DirectiveTaskLinkingTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public DirectiveTaskLinkingTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task Department_head_links_an_existing_task_and_it_shows_up_everywhere_BD01_02_05_06_07()
    {
        var pmo = await SeedEngineerAsync("linking_pmo1@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("linking_opexec1@pulse.io", Roles.OperatingExecutive);
        var head = await SeedEngineerAsync("linking_head1@pulse.io", Roles.HeadOfRnD);
        var pmoClient = await AuthenticatedClientAsync("linking_pmo1@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("linking_opexec1@pulse.io");
        var headClient = await AuthenticatedClientAsync("linking_head1@pulse.io");

        var deptResp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Linking Dept", headId = head.Id });
        var dept = (await deptResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        var assign = await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "Ship the new onboarding flow",
            departmentIds = new[] { dept.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "High",
        });
        var directive = (await assign.Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data![0];

        var team = await SeedTeamAsync("Linking Team", department: "Linking Dept");
        await AssignEngineerToTeamAsync(head.Id, team.Id);
        var project = await SeedProjectAsync("Linking Project", ownerTeamId: team.Id);
        var task = await SeedTaskAsync("Build onboarding screen", project.Id, dueDaysFromNow: 5);

        var link = await headClient.PostAsJsonAsync($"/api/v1/tasks/{task.Id}/directive", new { directiveId = directive.Id, reason = (string?)null });
        link.StatusCode.Should().Be(HttpStatusCode.OK);
        var linkedTask = (await link.Content.ReadFromJsonAsync<ApiResponse<TaskDto>>(JsonOpts))!.Data!;
        linkedTask.DirectiveId.Should().Be(directive.Id);
        linkedTask.DirectiveTitle.Should().Be("Ship the new onboarding flow"); // BD-05

        var getTask = await headClient.GetAsync($"/api/v1/tasks/{task.Id}");
        var taskDetail = (await getTask.Content.ReadFromJsonAsync<ApiResponse<TaskDto>>(JsonOpts))!.Data!;
        taskDetail.DirectiveTitle.Should().Be("Ship the new onboarding flow");

        var listTasks = await headClient.GetAsync($"/api/v1/tasks?projectId={project.Id}");
        var tasksList = (await listTasks.Content.ReadFromJsonAsync<ApiResponse<PagedResult<TaskDto>>>(JsonOpts))!.Data!;
        tasksList.Items.Should().ContainSingle(t => t.Id == task.Id && t.DirectiveTitle == "Ship the new onboarding flow");

        var getDirective = await headClient.GetAsync($"/api/v1/directives/{directive.Id}");
        var detail = (await getDirective.Content.ReadFromJsonAsync<ApiResponse<DirectiveDetailDto>>(JsonOpts))!.Data!;
        detail.LinkedTasks.Should().ContainSingle(t => t.TaskId == task.Id); // BD-07
        detail.Progress.LinkedTaskCount.Should().Be(1); // BD-06
        detail.Progress.DoneTaskCount.Should().Be(0);
    }

    // Leadership/Operating Executive genuinely hold no tasks.edit grant of their own (same
    // "read-only across the organisation" shape as Executive, plus their own directive-specific
    // grants) — section 5.3's "may break it down into tasks if they have access to a project" is
    // the exception, not the rule, and isn't realistic to set up generically here. The remaining
    // scenarios use the department-routed path (BD-01's primary, structured workflow), where a real
    // department head's existing tasks.edit access makes the assignee-side/stranger distinction
    // observable without an unrelated permission gap getting in the way.

    [Fact]
    public async Task Linking_a_task_due_after_the_directive_requires_a_reason_BD04()
    {
        var pmo = await SeedEngineerAsync("linking_pmo2@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("linking_opexec2@pulse.io", Roles.OperatingExecutive);
        var head = await SeedEngineerAsync("linking_head2@pulse.io", Roles.HeadOfRnD);
        var pmoClient = await AuthenticatedClientAsync("linking_pmo2@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("linking_opexec2@pulse.io");
        var headClient = await AuthenticatedClientAsync("linking_head2@pulse.io");

        var deptResp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Linking Dept 2", headId = head.Id });
        var dept = (await deptResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        var assign = await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "Short-lived initiative",
            departmentIds = new[] { dept.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7),
            priority = "Medium",
        });
        var directive = (await assign.Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data![0];

        var team = await SeedTeamAsync("Linking Team 2", department: "Linking Dept 2");
        await AssignEngineerToTeamAsync(head.Id, team.Id);
        var project = await SeedProjectAsync("Linking Project 2", ownerTeamId: team.Id);
        var lateTask = await SeedTaskAsync("Long-running task", project.Id, dueDaysFromNow: 60);

        var withoutReason = await headClient.PostAsJsonAsync($"/api/v1/tasks/{lateTask.Id}/directive", new { directiveId = directive.Id, reason = (string?)null });
        withoutReason.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var withReason = await headClient.PostAsJsonAsync($"/api/v1/tasks/{lateTask.Id}/directive",
            new { directiveId = directive.Id, reason = "This spans two initiatives; kept open longer deliberately." });
        withReason.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_the_directives_assignee_side_can_link_or_unlink_a_task()
    {
        var pmo = await SeedEngineerAsync("linking_pmo3@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("linking_opexec3@pulse.io", Roles.OperatingExecutive);
        var head = await SeedEngineerAsync("linking_head3@pulse.io", Roles.HeadOfRnD);
        var strangerHead = await SeedEngineerAsync("linking_stranger3@pulse.io", Roles.HeadOfDesign);
        var pmoClient = await AuthenticatedClientAsync("linking_pmo3@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("linking_opexec3@pulse.io");
        var headClient = await AuthenticatedClientAsync("linking_head3@pulse.io");
        var strangerClient = await AuthenticatedClientAsync("linking_stranger3@pulse.io");

        var deptResp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Linking Dept 3", headId = head.Id });
        var dept = (await deptResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        var assign = await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "Restricted directive",
            departmentIds = new[] { dept.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "Low",
        });
        var directive = (await assign.Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data![0];

        var team = await SeedTeamAsync("Linking Team 3", department: "Linking Dept 3");
        await AssignEngineerToTeamAsync(head.Id, team.Id);
        var project = await SeedProjectAsync("Linking Project 3", ownerTeamId: team.Id);
        var task = await SeedTaskAsync("Some task", project.Id, dueDaysFromNow: 5);

        var forbidden = await strangerClient.PostAsJsonAsync($"/api/v1/tasks/{task.Id}/directive", new { directiveId = directive.Id, reason = (string?)null });
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var allowed = await headClient.PostAsJsonAsync($"/api/v1/tasks/{task.Id}/directive", new { directiveId = directive.Id, reason = (string?)null });
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);

        var unlinkForbidden = await strangerClient.DeleteAsync($"/api/v1/tasks/{task.Id}/directive");
        unlinkForbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var unlinkAllowed = await headClient.DeleteAsync($"/api/v1/tasks/{task.Id}/directive");
        unlinkAllowed.StatusCode.Should().Be(HttpStatusCode.OK);
        var unlinked = (await unlinkAllowed.Content.ReadFromJsonAsync<ApiResponse<TaskDto>>(JsonOpts))!.Data!;
        unlinked.DirectiveId.Should().BeNull();
    }

    [Fact]
    public async Task Marking_the_only_linked_task_done_notifies_the_directives_assignee_BD08()
    {
        var pmo = await SeedEngineerAsync("linking_pmo4@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("linking_opexec4@pulse.io", Roles.OperatingExecutive);
        var head = await SeedEngineerAsync("linking_head4@pulse.io", Roles.HeadOfRnD);
        var pmoClient = await AuthenticatedClientAsync("linking_pmo4@pulse.io");
        var opExecClient = await AuthenticatedClientAsync("linking_opexec4@pulse.io");
        var headClient = await AuthenticatedClientAsync("linking_head4@pulse.io");

        var deptResp = await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Linking Dept 4", headId = head.Id });
        var dept = (await deptResp.Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;

        var assign = await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "Single-task directive",
            departmentIds = new[] { dept.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "Medium",
        });
        var directive = (await assign.Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data![0];

        var team = await SeedTeamAsync("Linking Team 4", department: "Linking Dept 4");
        await AssignEngineerToTeamAsync(head.Id, team.Id);
        var project = await SeedProjectAsync("Linking Project 4", ownerTeamId: team.Id);
        var task = await SeedTaskAsync("Only task", project.Id, dueDaysFromNow: 20, assigneeId: head.Id);

        var link = await headClient.PostAsJsonAsync($"/api/v1/tasks/{task.Id}/directive", new { directiveId = directive.Id, reason = (string?)null });
        link.StatusCode.Should().Be(HttpStatusCode.OK);

        var markDone = await headClient.PatchAsJsonAsync($"/api/v1/tasks/{task.Id}", new { markDone = true });
        markDone.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        // The directive is department-routed, so its assignee side is the department's head.
        var notification = await db.Notifications
            .Where(n => n.UserId == head.Id && n.Kind == NotificationKind.DirectiveAllLinkedTasksDone)
            .FirstOrDefaultAsync();
        notification.Should().NotBeNull("the directive's assignee (its department's head) should be prompted once every linked task is done");
    }

    [Fact]
    public async Task A_linked_task_finished_by_accepting_its_QA_task_also_prompts_the_assignee_BD08()
    {
        var pmo = await SeedEngineerAsync("linking_pmo5@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("linking_opexec5@pulse.io", Roles.OperatingExecutive);
        var head = await SeedEngineerAsync("linking_head5@pulse.io", Roles.HeadOfRnD);
        var pmoClient = await AuthenticatedClientAsync(pmo.Email);
        var opExecClient = await AuthenticatedClientAsync(opExec.Email);
        var headClient = await AuthenticatedClientAsync(head.Email);
        var dept = (await (await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Linking Dept 5", headId = head.Id }))
            .Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;
        var directive = (await (await opExecClient.PostAsJsonAsync("/api/v1/directives/departments", new
        {
            title = "QA-finished directive",
            departmentIds = new[] { dept.Id },
            dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30),
            priority = "Medium",
        })).Content.ReadFromJsonAsync<ApiResponse<List<DirectiveDto>>>(JsonOpts))!.Data![0];
        var team = await SeedTeamAsync("Linking Team 5", department: "Linking Dept 5");
        await AssignEngineerToTeamAsync(head.Id, team.Id);
        var project = await SeedProjectAsync("Linking Project 5", ownerTeamId: team.Id);
        var task = await SeedTaskAsync("Needs QA", project.Id, assigneeId: head.Id, requiresQa: true);
        var qaTask = await SeedTaskAsync("Review it", project.Id, assigneeId: head.Id);
        (await headClient.PostAsJsonAsync($"/api/v1/tasks/{task.Id}/directive", new { directiveId = directive.Id, reason = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        using (var setup = Factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<PulseDbContext>();
            var parent = await db.Tasks.FirstAsync(t => t.Id == task.Id);
            var child = await db.Tasks.FirstAsync(t => t.Id == qaTask.Id);
            parent.SendToQa(head.Id);
            child.SetParentTaskId(parent.Id);
            parent.SetQaTaskId(child.Id);
            await db.SaveChangesAsync();
        }

        var accept = await headClient.PatchAsJsonAsync($"/api/v1/tasks/{qaTask.Id}", new { markDone = true });

        accept.StatusCode.Should().Be(HttpStatusCode.OK);
        using var scope = Factory.Services.CreateScope();
        var after = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        (await after.Notifications.AnyAsync(n => n.UserId == head.Id && n.Kind == NotificationKind.DirectiveAllLinkedTasksDone))
            .Should().BeTrue();
    }
}
