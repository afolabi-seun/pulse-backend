using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Departments;
using Pulse.Application.Directives;
using Pulse.Application.Reports;
using Pulse.Domain.Directives;
using Pulse.Domain.Engineers;
using Pulse.Domain.Notifications;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Directives;

[Collection("Integration")]
public class DirectiveRemindersAndReportTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public DirectiveRemindersAndReportTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static DateOnly InDays(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days);

    [Fact]
    public async Task Each_reminder_and_the_overdue_notice_is_sent_once()
    {
        var leader = await SeedEngineerAsync("reminder_leader@pulse.io", Roles.Leadership);
        var opExec = await SeedEngineerAsync("reminder_opexec@pulse.io", Roles.OperatingExecutive);
        using (var setup = Factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<PulseDbContext>();
            foreach (var days in new[] { 3, 0, -1 })
                db.Directives.Add(Directive.Create($"Due in {days}", null, null, leader.Id, opExec.Id, InDays(days), DirectivePriority.Low));
            await db.SaveChangesAsync();
        }

        for (var run = 0; run < 2; run++)
        {
            using var scope = Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DirectiveReminderJob>().RunAsync();
        }

        using var after = Factory.Services.CreateScope();
        var notifications = await after.ServiceProvider.GetRequiredService<PulseDbContext>().Notifications
            .Where(n => n.UserId == leader.Id || n.UserId == opExec.Id).ToListAsync();
        notifications.Count(n => n.UserId == opExec.Id && n.Kind == NotificationKind.DirectiveDueDateReminder).Should().Be(2);
        notifications.Count(n => n.UserId == leader.Id && n.Kind == NotificationKind.DirectiveDueDateReminder).Should().Be(2);
        notifications.Count(n => n.UserId == leader.Id && n.Kind == NotificationKind.DirectiveOverdue).Should().Be(1);
        notifications.Count(n => n.UserId == opExec.Id && n.Kind == NotificationKind.DirectiveOverdue).Should().Be(0);
    }

    [Fact]
    public async Task Leadership_report_shows_directives_only_to_those_who_may_see_them()
    {
        var pmo = await SeedEngineerAsync("report_pmo@pulse.io", Roles.HeadOfPmo);
        var opExec = await SeedEngineerAsync("report_opexec@pulse.io", Roles.OperatingExecutive);
        var head = await SeedEngineerAsync("report_head@pulse.io", Roles.HeadOfRnD);
        var executive = await SeedEngineerAsync("report_exec@pulse.io", Roles.Executive);
        var pmoClient = await AuthenticatedClientAsync(pmo.Email);
        var opExecClient = await AuthenticatedClientAsync(opExec.Email);
        var dept = (await (await pmoClient.PostAsJsonAsync("/api/v1/departments", new { name = "Report Dept", headId = head.Id }))
            .Content.ReadFromJsonAsync<ApiResponse<DepartmentDto>>(JsonOpts))!.Data!;
        (await opExecClient.PostAsJsonAsync("/api/v1/directives/departments",
            new { title = "Report me", departmentIds = new[] { dept.Id }, dueDate = InDays(2), priority = "High" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        async Task<IReadOnlyList<DirectiveReportEntry>> ReportAsync(string email)
        {
            var response = await (await AuthenticatedClientAsync(email)).GetAsync("/api/v1/reports/leadership");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<ApiResponse<LeadershipReportDto>>(JsonOpts))!.Data!.Directives;
        }

        var entry = (await ReportAsync(opExec.Email)).Should().ContainSingle(d => d.Title == "Report me").Subject;
        entry.ReportStatus.Should().Be("AtRisk");
        entry.DepartmentName.Should().Be("Report Dept");
        entry.AssignedToName.Should().Be(head.Name);
        (await ReportAsync(head.Email)).Should().ContainSingle(d => d.Title == "Report me");
        (await ReportAsync(executive.Email)).Should().BeEmpty();
        (await ReportAsync(pmo.Email)).Should().BeEmpty();
    }
}
