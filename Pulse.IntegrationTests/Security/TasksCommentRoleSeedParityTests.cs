using Pulse.Application.Comments.Commands;
using Pulse.Application.Comments.Queries;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2, ProjectAccessPolicy batch 5: ListCommentsHandler (tasks.comment, view) and
/// AddCommentHandler (tasks.comment, add) cut over to resolved permission+scope, reusing the new
/// CanViewTaskAsync/CanAccessTaskAsync Scope-accepting overloads. No seed correction needed.
///
/// Unlike every earlier seed with an org-wide read bypass, Executive/HR/Accountant are deliberately
/// NOT seeded here — their real access doesn't reduce to one flat scope — so this proves two things
/// side by side: the four GlobalRoles succeed *and* are seeded, while Executive/HR/Accountant succeed
/// via their own separate bypass *and* are confirmed absent from the seed.
/// </summary>
[Collection("Integration")]
public class TasksCommentRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TasksCommentRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] GlobalRoles =
        [Roles.ProductManager, Roles.ProjectManager, Roles.HeadOfPmo, Roles.HeadOfProduct];

    private static readonly string[] DepartmentHeadRoles =
        [Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    [Theory]
    [MemberData(nameof(GlobalRolesData))]
    public async Task A_GlobalRoles_member_can_view_and_add_comments_on_an_unrelated_task(string role)
    {
        var taskId = await SeedUnrelatedTaskAsync(role);
        var actor = await SeedEngineerAsync($"parity_global_{role}@pulse.io", role);

        (await ViewSucceedsAsync(taskId, actor.Id, role)).Should().BeTrue($"role '{role}' is in ProjectAccessPolicy.GlobalRoles");
        (await AddSucceedsAsync(taskId, actor.Id, role)).Should().BeTrue($"role '{role}' is in ProjectAccessPolicy.GlobalRoles");
    }

    public static IEnumerable<object[]> GlobalRolesData() => GlobalRoles.Select(r => new object[] { r });

    [Fact]
    public async Task Role_permissions_seeds_Organisation_for_exactly_the_four_GlobalRoles()
    {
        var seededRoles = await RolesGrantedScopeAsync("Organisation");
        seededRoles.Should().BeEquivalentTo(GlobalRoles,
            "role_permissions' tasks.comment seed must be exactly ProjectAccessPolicy.GlobalRoles — Executive/HR/Accountant are deliberately excluded");
    }

    [Theory]
    [InlineData(Roles.Executive)]
    [InlineData(Roles.HR)]
    [InlineData(Roles.Accountant)]
    public async Task An_org_read_only_viewer_can_view_an_unrelated_task_via_its_own_bypass_but_is_not_seeded(string role)
    {
        var taskId = await SeedUnrelatedTaskAsync($"view-{role}");
        var actor = await SeedEngineerAsync($"parity_orov_{role}@pulse.io", role);

        (await ViewSucceedsAsync(taskId, actor.Id, role)).Should().BeTrue(
            $"role '{role}' views via IsOrgReadOnlyViewer's own unconditional bypass, never via role_permissions");

        var seededRoles = await RolesGrantedScopeAsync("Organisation");
        seededRoles.Should().NotContain(role,
            $"role '{role}'s view access doesn't reduce to one flat scope shared with add");
    }

    [Fact]
    public async Task Executive_can_add_a_comment_on_a_non_personal_unrelated_task_via_its_own_bypass_but_is_not_seeded()
    {
        var taskId = await SeedUnrelatedTaskAsync("add-executive");
        var actor = await SeedEngineerAsync("parity_exec_add@pulse.io", Roles.Executive);

        (await AddSucceedsAsync(taskId, actor.Id, Roles.Executive)).Should().BeTrue(
            "Executive adds via its own explicit, non-personal-project bypass, never via role_permissions");

        var seededRoles = await RolesGrantedScopeAsync("Organisation");
        seededRoles.Should().NotContain(Roles.Executive);
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'tasks.comment' and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for this permission");
    }

    [Fact]
    public async Task Role_permissions_grants_scopes_for_TeamLead_and_department_heads_that_exactly_match_what_the_handlers_restrict()
    {
        var teamRoles = new HashSet<string>();
        var departmentRoles = new HashSet<string>();
        foreach (var role in new[] { Roles.TeamLead }.Concat(DepartmentHeadRoles))
        {
            var (viewOwn, viewStranger, addOwn, addStranger) = await RestrictedAbilityAsync(role);
            viewOwn.Should().BeTrue($"role '{role}' should always view comments on its own realm's task");
            addOwn.Should().BeTrue($"role '{role}' should always add a comment on its own realm's task");
            viewStranger.Should().BeFalse($"role '{role}' should never view comments on a wholly unrelated task");
            addStranger.Should().BeFalse($"role '{role}' should never add a comment on a wholly unrelated task");

            if (role == Roles.TeamLead)
                teamRoles.Add(role);
            else
                departmentRoles.Add(role);
        }

        var seededTeamRoles = await RolesGrantedScopeAsync("Team");
        var seededDepartmentRoles = await RolesGrantedScopeAsync("Department");

        seededTeamRoles.Should().BeEquivalentTo(teamRoles, "only TeamLead is seeded at Team scope for tasks.comment");
        seededDepartmentRoles.Should().BeEquivalentTo(departmentRoles, "the five remaining department heads are seeded at Department scope for tasks.comment");
    }

    /// <summary>Returns (views own realm's task, views stranger's task, adds to own realm's task, adds
    /// to stranger's task). TeamLead's own realm is a project owned by its REAL led team; a department
    /// head's is a project owned by another team in its own department.</summary>
    private async Task<(bool ViewOwn, bool ViewStranger, bool AddOwn, bool AddStranger)> RestrictedAbilityAsync(string role)
    {
        Engineer actor;
        Pulse.Domain.Projects.Project ownRealmProject;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_restricted_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"Led Team {role}", teamLeadId: actor.Id, department: "Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownRealmProject = await SeedProjectAsync($"Comment Parity Own Project {role}", ownerTeamId: ledTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_restricted_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"Own Dept Team {role}", department: "Actor Dept");
            ownRealmProject = await SeedProjectAsync($"Comment Parity Own Project {role}", ownerTeamId: ownDeptTeam.Id);
        }

        var ownTask = await SeedTaskAsync("Comment parity task own", ownRealmProject.Id);
        var strangerTaskId = await SeedUnrelatedTaskAsync($"restricted-{role}");

        var viewOwn = await ViewSucceedsAsync(ownTask.Id, actor.Id, role);
        var viewStranger = await ViewSucceedsAsync(strangerTaskId, actor.Id, role);
        var addOwn = await AddSucceedsAsync(ownTask.Id, actor.Id, role);
        var addStranger = await AddSucceedsAsync(strangerTaskId, actor.Id, role);
        return (viewOwn, viewStranger, addOwn, addStranger);
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'tasks.comment' and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }

    private async Task<Guid> SeedUnrelatedTaskAsync(string roleSuffix)
    {
        var strangerTeam = await SeedTeamAsync($"Stranger Team {roleSuffix}", department: "Stranger Dept");
        var project = await SeedProjectAsync($"Comment Parity Project {roleSuffix}", ownerTeamId: strangerTeam.Id);
        var task = await SeedTaskAsync("Comment parity task", project.Id);
        return task.Id;
    }

    private async Task<bool> ViewSucceedsAsync(Guid taskId, Guid actorId, string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var handler = new ListCommentsHandler(
            sp.GetRequiredService<ITaskCommentRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new ListCommentsQuery(taskId, actorId, role), default);
        return result.IsSuccess;
    }

    private async Task<bool> AddSucceedsAsync(Guid taskId, Guid actorId, string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var handler = new AddCommentHandler(
            sp.GetRequiredService<ITaskCommentRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<Pulse.Application.Notifications.INotificationDispatcher>(),
            sp.GetRequiredService<IAppSettings>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new AddCommentCommand(taskId, actorId, "Parity probe comment", role), default);
        return result.IsSuccess;
    }
}
