using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Overwork;
using Pulse.Application.Tasks.Queries;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: parity proof that the existing tasks.view seed, already proven against
/// GetTaskHandler by TasksViewRoleSeedParityTests, ALSO matches ListTasksHandler's own roster-filter
/// mechanism — a genuinely different real method that re-derives the same role classification
/// locally (building deptFilter/deptProjectIds/etc. lists in bulk, for an org-wide browse) rather
/// than calling CanViewTaskAsync per task. Ported verbatim from Cadence's own parity test for this
/// method.
///
/// Engineer/Designer are excluded: they take a wholly separate code path in ListTasksHandler
/// (project membership or own-tasks-only), never reach the tasks.view scope resolution at all, and
/// are deliberately left unseeded for this permission (same reasoning as
/// TasksViewRoleSeedParityTests).
/// </summary>
[Collection("Integration")]
public class ListTasksRosterFilterRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public ListTasksRosterFilterRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] GlobalRoles =
        [Roles.ProductManager, Roles.ProjectManager, Roles.HeadOfPmo, Roles.HeadOfProduct];
    private static readonly string[] OrgReadOnlyRoles = [Roles.Executive, Roles.HR, Roles.Accountant];
    private static readonly string[] NonGlobalHeads =
        [Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    [Theory]
    [MemberData(nameof(OrganisationRoleData))]
    public async Task Organisation_and_org_read_only_roles_see_a_wholly_unrelated_teams_task_browsing_org_wide(string role)
    {
        var (seesOwn, seesStranger) = await VisibilityAsync(role);

        seesOwn.Should().BeTrue($"role '{role}' should always see its own realm's task");
        seesStranger.Should().BeTrue($"role '{role}' is Organisation-equivalent for tasks.view and should see any task when browsing org-wide");
    }

    public static IEnumerable<object[]> OrganisationRoleData() => GlobalRoles.Concat(OrgReadOnlyRoles).Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(RestrictedRoleData))]
    public async Task Team_and_department_scoped_roles_do_not_see_an_unrelated_teams_task_browsing_org_wide(string role)
    {
        var (seesOwn, seesStranger) = await VisibilityAsync(role);

        seesOwn.Should().BeTrue($"role '{role}' should always see its own realm's task");
        seesStranger.Should().BeFalse($"role '{role}' should not see a wholly unrelated team's task when browsing org-wide");
    }

    public static IEnumerable<object[]> RestrictedRoleData() => new[] { Roles.TeamLead }.Concat(NonGlobalHeads).Select(r => new object[] { r });

    /// <summary>Returns (sees a task in its own realm's project, sees one in a wholly unrelated
    /// project), browsing with no ProjectId filter — the "broadly across projects" case the
    /// per-role roster filter is meant to narrow. TeamLead's own realm is a project owned by its REAL
    /// led team; a non-global head's is a project owned by ANOTHER team in its own department;
    /// everyone else's is a project owned by their own team. Both tasks are left unassigned, so a hit
    /// can only come from the project-id leg of the filter (deptProjectIds for leads/heads; no filter
    /// at all for Organisation-equivalent roles), never the assignee leg.</summary>
    private async Task<(bool SeesOwn, bool SeesStranger)> VisibilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Engineer actor;
        Domain.Projects.Project ownRealmProject;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_list_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"List Roster Led Team {role}", teamLeadId: actor.Id, department: "Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownRealmProject = await SeedProjectAsync($"List Roster Own {role}", ownerTeamId: ledTeam.Id);
        }
        else if (NonGlobalHeads.Contains(role))
        {
            var actorTeam = await SeedTeamAsync($"List Roster Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_list_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"List Roster Own Dept Team {role}", department: "Actor Dept");
            ownRealmProject = await SeedProjectAsync($"List Roster Own {role}", ownerTeamId: ownDeptTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"List Roster Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_list_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            ownRealmProject = await SeedProjectAsync($"List Roster Own {role}", ownerTeamId: actorTeam.Id);
        }
        var ownTask = await SeedTaskAsync("List roster parity task own", ownRealmProject.Id);

        var strangerTeam = await SeedTeamAsync($"List Roster Stranger Team {role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"List Roster Stranger {role}", ownerTeamId: strangerTeam.Id);
        var strangerTask = await SeedTaskAsync("List roster parity task stranger", strangerProject.Id);

        var handler = new ListTasksHandler(
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<ISprintRepository>(),
            sp.GetRequiredService<ISubtaskRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<OverworkThresholds>(),
            sp.GetRequiredService<IRoleAccessResolver>(),
            sp.GetRequiredService<Pulse.Application.Common.Interfaces.IDirectiveRepository>());

        var result = await handler.Handle(
            new ListTasksQuery(actor.Id, role, null, null, null, null, null, null, 100, null, IncludeBeforeReportingStart: true), default);
        result.IsSuccess.Should().BeTrue();

        var visibleTaskIds = result.Data!.Items.Select(t => t.Id).ToHashSet();
        return (visibleTaskIds.Contains(ownTask.Id), visibleTaskIds.Contains(strangerTask.Id));
    }
}
