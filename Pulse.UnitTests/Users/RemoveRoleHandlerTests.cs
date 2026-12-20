using Pulse.Application.Common.Interfaces;
using Pulse.Application.RoleManagement.Commands;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using Pulse.Domain.Teams;
using FluentAssertions;
using Moq;

namespace Pulse.UnitTests.Users;

public class RemoveRoleHandlerTests
{
    private readonly Mock<IEngineerRepository> _engineers = new();
    private readonly Mock<ITeamRepository> _teams = new();
    private readonly Mock<IAuditLogRepository> _audit = new();
    private readonly Mock<IRealtimeNotifier> _realtime = new();
    private readonly Mock<IRoleAssignmentSync> _roleAssignments = new();
    private readonly Mock<IRoleAccessResolver> _roleAccess = new();

    public RemoveRoleHandlerTests()
    {
        // Every test in this file acts as an unrestricted (Organisation-scoped) actor on a fresh,
        // never-persisted actorId, unless it overrides this itself.
        _roleAccess.Setup(r => r.ResolveAsync(It.IsAny<Guid>(), default))
            .ReturnsAsync(new Dictionary<string, Scope> { ["roles.assign"] = Scope.Organisation });

        // Only consulted when the removed role was the cached "primary" one — an empty default
        // here is fine for every test that isn't specifically exercising that recompute.
        _roleAssignments.Setup(r => r.ListActiveAsync(It.IsAny<Guid>(), default))
            .ReturnsAsync(Array.Empty<RoleAssignmentDetail>());
    }

    private RemoveRoleHandler CreateHandler() =>
        new(_engineers.Object, _teams.Object, _audit.Object, _realtime.Object, _roleAssignments.Object, _roleAccess.Object);

    private Engineer SeedEngineer(string role = Roles.Engineer)
    {
        var engineer = Engineer.Create("Dana Dev", "dana@pulse.io", "hash", role, 20, 14);
        _engineers.Setup(r => r.GetByIdAsync(engineer.Id, default)).ReturnsAsync(engineer);
        return engineer;
    }

    private void HoldsRoles(Engineer engineer, params string[] roles) =>
        _roleAccess.Setup(r => r.GetActiveRoleNamesAsync(engineer.Id, default)).ReturnsAsync(roles.ToHashSet());

    [Fact]
    public async Task Removing_a_held_role_ends_the_assignment_and_pushes_role_changed()
    {
        var engineer = SeedEngineer(Roles.Engineer); // cached primary stays Engineer — not the role removed
        HoldsRoles(engineer, Roles.Engineer, Roles.TeamLead);
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new RemoveRoleCommand(engineer.Id, Roles.TeamLead, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        _roleAssignments.Verify(r => r.EndAssignmentAsync(engineer.Id, Roles.TeamLead, default), Times.Once);
        _realtime.Verify(r => r.SendRoleChangedAsync(engineer.Id, default), Times.Once);
    }

    [Fact]
    public async Task Removing_the_cached_primary_role_recomputes_it_to_the_next_newest_active_assignment()
    {
        var engineer = SeedEngineer(Roles.TeamLead); // cached primary IS the role being removed
        HoldsRoles(engineer, Roles.Engineer, Roles.TeamLead);
        var actorId = Guid.NewGuid();
        _roleAssignments.Setup(r => r.ListActiveAsync(engineer.Id, default))
            .ReturnsAsync([new RoleAssignmentDetail(Guid.NewGuid(), engineer.Id, Roles.Engineer, null, null, null, DateTime.UtcNow)]);

        var result = await CreateHandler().Handle(
            new RemoveRoleCommand(engineer.Id, Roles.TeamLead, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        engineer.Role.Should().Be(Roles.Engineer);
    }

    [Fact]
    public async Task Removing_a_role_that_is_not_the_cached_primary_leaves_it_unchanged()
    {
        var engineer = SeedEngineer(Roles.TeamLead);
        HoldsRoles(engineer, Roles.Engineer, Roles.TeamLead);
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new RemoveRoleCommand(engineer.Id, Roles.Engineer, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        engineer.Role.Should().Be(Roles.TeamLead);
        _roleAssignments.Verify(r => r.ListActiveAsync(It.IsAny<Guid>(), default), Times.Never);
    }

    [Fact]
    public async Task Removing_a_role_not_currently_held_is_a_no_op()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        HoldsRoles(engineer, Roles.Engineer);
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new RemoveRoleCommand(engineer.Id, Roles.TeamLead, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        _roleAssignments.Verify(r => r.EndAssignmentAsync(It.IsAny<Guid>(), It.IsAny<string>(), default), Times.Never);
    }

    [Fact]
    public async Task Removing_someones_only_role_is_refused()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        HoldsRoles(engineer, Roles.Engineer);
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new RemoveRoleCommand(engineer.Id, Roles.Engineer, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("BUSINESS_RULE_VIOLATION");
        _roleAssignments.Verify(r => r.EndAssignmentAsync(It.IsAny<Guid>(), It.IsAny<string>(), default), Times.Never);
    }

    // RB-09: nobody can change a role they hold, even an unrestricted actor.

    [Fact]
    public async Task An_unrestricted_actor_cannot_remove_their_own_role()
    {
        var engineer = SeedEngineer(Roles.HeadOfPmo);
        HoldsRoles(engineer, Roles.HeadOfPmo, Roles.ProjectManager);

        var result = await CreateHandler().Handle(
            new RemoveRoleCommand(engineer.Id, Roles.ProjectManager, engineer.Id, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
        _engineers.Verify(r => r.SaveChangesAsync(default), Times.Never);
    }

    // Department scope: role-eligibility only (Pulse's own UserManagementScope shape).

    [Fact]
    public async Task A_department_scoped_caller_cannot_remove_a_role_outside_their_allowed_set()
    {
        var headId = SeedHead("Engineering");
        var engineer = SeedEngineer(Roles.HeadOfPmo);
        HoldsRoles(engineer, Roles.HeadOfPmo, Roles.Engineer);
        _roleAccess.Setup(r => r.ResolveAsync(headId, default))
            .ReturnsAsync(new Dictionary<string, Scope> { ["roles.assign"] = Scope.Department });

        var result = await CreateHandler().Handle(
            new RemoveRoleCommand(engineer.Id, Roles.HeadOfPmo, headId, Roles.HeadOfRnD, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    private Team SeedTeam(string department)
    {
        var team = Team.Create(department + " team", null, department);
        _teams.Setup(r => r.GetByIdAsync(team.Id, default)).ReturnsAsync(team);
        return team;
    }

    private Guid SeedHead(string department)
    {
        var head = Engineer.Create("Hana Head", "hana@pulse.io", "hash", Roles.HeadOfRnD, 20, 14);
        head.AssignToTeam(SeedTeam(department).Id);
        _engineers.Setup(r => r.GetByIdAsync(head.Id, default)).ReturnsAsync(head);
        return head.Id;
    }

    [Theory]
    [InlineData(Roles.Engineer, "Design")]      // someone in another department
    [InlineData(Roles.Executive, "Engineering")] // someone whose role a head may not manage
    public async Task A_department_scoped_caller_cannot_act_on_someone_outside_their_reach(string targetRole, string targetDepartment)
    {
        var headId = SeedHead("Engineering");
        var engineer = SeedEngineer(targetRole);
        engineer.AssignToTeam(SeedTeam(targetDepartment).Id);
        HoldsRoles(engineer, Roles.Engineer, Roles.TeamLead);
        _roleAccess.Setup(r => r.ResolveAsync(headId, default))
            .ReturnsAsync(new Dictionary<string, Scope> { ["roles.assign"] = Scope.Department });

        var result = await CreateHandler().Handle(new RemoveRoleCommand(engineer.Id, Roles.TeamLead, headId, Roles.HeadOfRnD, null), default);

        result.ErrorCode.Should().Be("FORBIDDEN");
        engineer.Role.Should().Be(targetRole);
    }
}
