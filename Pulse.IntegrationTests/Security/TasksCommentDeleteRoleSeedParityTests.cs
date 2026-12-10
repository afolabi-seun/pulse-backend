using Pulse.Application.Comments.Commands;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2, ProjectAccessPolicy batch 5: DeleteCommentHandler cut over to resolved
/// "tasks.comment.delete" permission+scope. This grant is an UNCONDITIONAL, org-wide TeamLeadOrAbove
/// classification — unlike tasks.comment's own Team/Department/Organisation tiers, there is no
/// task/project/department realm check at all, so a stranger's comment (on a task in a wholly
/// unrelated project) isolates the check just as well as an own-realm one would. Deleting your OWN
/// comment is a separate, unconditional grant outside this permission entirely. No seed correction
/// needed.
/// </summary>
[Collection("Integration")]
public class TasksCommentDeleteRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public TasksCommentDeleteRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] TeamLeadOrAboveTen =
    [
        Roles.TeamLead, Roles.ProductManager, Roles.ProjectManager,
        Roles.HeadOfRnD, Roles.HeadOfProduct, Roles.HeadOfDesign, Roles.HeadOfPmo,
        Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    private static readonly string[] EverybodyElse =
        [Roles.Engineer, Roles.Designer, Roles.Executive, Roles.HR, Roles.Accountant];

    [Theory]
    [MemberData(nameof(TeamLeadOrAboveData))]
    public async Task A_TeamLeadOrAbove_role_can_delete_someone_elses_comment_unconditionally(string role)
    {
        var actor = await SeedEngineerAsync($"parity_delete_lead_{role}@pulse.io", role);
        var strangerComment = await SeedStrangerCommentAsync(role);

        (await DeleteSucceedsAsync(strangerComment, actor.Id, role)).Should().BeTrue(
            $"role '{role}' is in the TeamLeadOrAbove set and should delete any comment unconditionally");
    }

    public static IEnumerable<object[]> TeamLeadOrAboveData() => TeamLeadOrAboveTen.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(EverybodyElseData))]
    public async Task Every_other_role_cannot_delete_someone_elses_comment(string role)
    {
        var actor = await SeedEngineerAsync($"parity_delete_other_{role}@pulse.io", role);
        var strangerComment = await SeedStrangerCommentAsync(role);

        (await DeleteSucceedsAsync(strangerComment, actor.Id, role)).Should().BeFalse(
            $"role '{role}' is not in the TeamLeadOrAbove set and should not delete someone else's comment");
    }

    public static IEnumerable<object[]> EverybodyElseData() => EverybodyElse.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(TeamLeadOrAboveData))]
    [MemberData(nameof(EverybodyElseData))]
    public async Task Every_role_can_always_delete_its_own_comment(string role)
    {
        var actor = await SeedEngineerAsync($"parity_delete_own_{role}@pulse.io", role);
        var ownComment = await SeedOwnCommentAsync(actor.Id);

        (await DeleteSucceedsAsync(ownComment, actor.Id, role)).Should().BeTrue(
            $"role '{role}' should always delete its own comment, regardless of tasks.comment.delete");
    }

    [Fact]
    public async Task Role_permissions_seeds_Organisation_for_exactly_the_TeamLeadOrAbove_ten()
    {
        var seededRoles = await RolesGrantedOrganisationScopeAsync();
        seededRoles.Should().BeEquivalentTo(TeamLeadOrAboveTen,
            "role_permissions' tasks.comment.delete seed must be exactly the TeamLeadOrAbove ten");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct scope from role_permissions
            where permission_key = 'tasks.comment.delete' and scope <> 'Organisation'
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation rows are seeded for this permission");
    }

    private async Task<Guid> SeedStrangerCommentAsync(string roleSuffix)
    {
        var strangerTeam = await SeedTeamAsync($"Delete Parity Stranger Team {roleSuffix}", department: "Stranger Dept");
        var project = await SeedProjectAsync($"Delete Parity Stranger Project {roleSuffix}", ownerTeamId: strangerTeam.Id);
        var task = await SeedTaskAsync("Delete parity stranger task", project.Id);

        using var scope = Factory.Services.CreateScope();
        var comments = scope.ServiceProvider.GetRequiredService<ITaskCommentRepository>();
        var comment = Pulse.Domain.Tasks.TaskComment.Create(task.Id, Guid.NewGuid(), "Stranger's own comment");
        await comments.AddAsync(comment, default);
        await comments.SaveChangesAsync(default);
        return comment.Id;
    }

    private async Task<Guid> SeedOwnCommentAsync(Guid authorId)
    {
        var project = await SeedProjectAsync($"Delete Parity Own Project {authorId}");
        var task = await SeedTaskAsync("Delete parity own task", project.Id);

        using var scope = Factory.Services.CreateScope();
        var comments = scope.ServiceProvider.GetRequiredService<ITaskCommentRepository>();
        var comment = Pulse.Domain.Tasks.TaskComment.Create(task.Id, authorId, "My own comment");
        await comments.AddAsync(comment, default);
        await comments.SaveChangesAsync(default);
        return comment.Id;
    }

    private async Task<bool> DeleteSucceedsAsync(Guid commentId, Guid actorId, string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var handler = new DeleteCommentHandler(
            sp.GetRequiredService<ITaskCommentRepository>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new DeleteCommentCommand(commentId, actorId, role), default);
        return result.IsSuccess;
    }

    private async Task<HashSet<string>> RolesGrantedOrganisationScopeAsync()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = 'tasks.comment.delete' and rp.scope = 'Organisation'
            """;
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
