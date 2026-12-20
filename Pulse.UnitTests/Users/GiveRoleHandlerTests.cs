using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Application.RoleManagement;
using Pulse.Application.RoleManagement.Commands;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;
using Pulse.Domain.Teams;
using FluentAssertions;
using Moq;

namespace Pulse.UnitTests.Users;

public class GiveRoleHandlerTests
{
    private readonly Mock<IEngineerRepository> _engineers = new();
    private readonly Mock<ITeamRepository> _teams = new();
    private readonly Mock<IAuditLogRepository> _audit = new();
    private readonly Mock<IRealtimeNotifier> _realtime = new();
    private readonly Mock<IRoleAssignmentSync> _roleAssignments = new();
    private readonly Mock<IRoleAccessResolver> _roleAccess = new();

    private readonly Mock<IRoleRepository> _roles = new();
    private readonly Mock<IRoleAssignmentRequestRepository> _requests = new();

    public GiveRoleHandlerTests()
    {
        // Every test in this file acts as an unrestricted (Organisation-scoped) actor on a fresh,
        // never-persisted actorId, unless it overrides this itself.
        _roleAccess.Setup(r => r.ResolveAsync(It.IsAny<Guid>(), default))
            .ReturnsAsync(new Dictionary<string, Scope> { ["roles.assign"] = Scope.Organisation });

        // RB-04: the target doesn't already hold the role being given, unless a test says otherwise.
        _roleAccess.Setup(r => r.GetActiveRoleNamesAsync(It.IsAny<Guid>(), default))
            .ReturnsAsync(new HashSet<string>());
    }

    private GiveRoleHandler CreateHandler() =>
        new(_engineers.Object, _teams.Object, _audit.Object, _realtime.Object, _roleAssignments.Object, _roleAccess.Object,
            _roles.Object, _requests.Object,
            new RoleAssignmentRequestNotifier(_engineers.Object, _roles.Object, new Mock<INotificationDispatcher>().Object, new Mock<IAppSettings>().Object));

    private Engineer SeedEngineer(string role = Roles.Engineer)
    {
        var engineer = Engineer.Create("Dana Dev", "dana@pulse.io", "hash", role, 20, 14);
        _engineers.Setup(r => r.GetByIdAsync(engineer.Id, default)).ReturnsAsync(engineer);
        return engineer;
    }

    [Fact]
    public async Task Giving_a_new_role_pushes_role_changed_and_becomes_the_cached_primary_role()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.TeamLead, null, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        engineer.Role.Should().Be(Roles.TeamLead);
        _roleAssignments.Verify(r => r.EnsureAssignedAsync(engineer.Id, engineer.OrganizationId, Roles.TeamLead, actorId, null, default), Times.Once);
        _realtime.Verify(r => r.SendRoleChangedAsync(engineer.Id, default), Times.Once);
    }

    [Fact]
    public async Task Giving_a_role_already_held_is_a_no_op()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        var actorId = Guid.NewGuid();
        _roleAccess.Setup(r => r.GetActiveRoleNamesAsync(engineer.Id, default))
            .ReturnsAsync(new HashSet<string> { Roles.Engineer });

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.Engineer, null, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        _roleAssignments.Verify(r => r.EnsureAssignedAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()), Times.Never);
        _realtime.Verify(r => r.SendRoleChangedAsync(It.IsAny<Guid>(), default), Times.Never);
    }

    [Fact]
    public async Task Invalid_role_fails_before_saving_and_does_not_push()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, "not_a_real_role", null, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("VALIDATION_ERROR");
        _engineers.Verify(r => r.SaveChangesAsync(default), Times.Never);
        _realtime.Verify(r => r.SendRoleChangedAsync(It.IsAny<Guid>(), default), Times.Never);
    }

    [Fact]
    public async Task An_end_date_in_the_past_is_rejected()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        var actorId = Guid.NewGuid();
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.TeamLead, yesterday, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("VALIDATION_ERROR");
        _engineers.Verify(r => r.SaveChangesAsync(default), Times.Never);
    }

    // RB-09: nobody can change a role they hold, even an unrestricted actor.

    [Fact]
    public async Task An_unrestricted_actor_cannot_give_themselves_a_role()
    {
        var engineer = SeedEngineer(Roles.HeadOfPmo);

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.ProjectManager, null, engineer.Id, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
        _engineers.Verify(r => r.SaveChangesAsync(default), Times.Never);
    }

    // Department scope: role-eligibility only (Pulse's own UserManagementScope shape) — the role
    // being GIVEN must be one the caller's department may hold; no team/department membership check
    // on the target (deliberately different from Cadence - see UserManagementScope's own doc comment).

    [Fact]
    public async Task A_department_scoped_caller_cannot_give_a_role_outside_their_allowed_set()
    {
        var headId = SeedHead("Engineering");
        var engineer = SeedEngineer(Roles.Engineer);
        _roleAccess.Setup(r => r.ResolveAsync(headId, default))
            .ReturnsAsync(new Dictionary<string, Scope> { ["roles.assign"] = Scope.Department });

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.HeadOfPmo, null, headId, Roles.HeadOfRnD, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
        _engineers.Verify(r => r.SaveChangesAsync(default), Times.Never);
    }

    [Fact]
    public async Task A_department_scoped_caller_can_give_an_allowed_role_in_their_own_department()
    {
        var headId = SeedHead("Engineering");
        var engineer = SeedEngineer(Roles.Engineer);
        _roleAccess.Setup(r => r.ResolveAsync(headId, default))
            .ReturnsAsync(new Dictionary<string, Scope> { ["roles.assign"] = Scope.Department });

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.TeamLead, null, headId, Roles.HeadOfRnD, null), default);

        result.IsSuccess.Should().BeTrue();
        engineer.Role.Should().Be(Roles.TeamLead);
    }

    // A sensitive role (any permission above the Standard tier) waits for a second person.

    private void MakeSensitive(string roleName)
    {
        var role = Pulse.Domain.RoleManagement.Role.Create(roleName, Guid.NewGuid());
        role.Grant("roles.manage", Scope.Organisation);
        _roles.Setup(r => r.GetByNameAsync(roleName, default)).ReturnsAsync(role);
        _roles.Setup(r => r.ListPermissionHoldersAsync("roles.manage", Scope.Organisation, default))
            .ReturnsAsync(Array.Empty<Engineer>());
    }

    [Fact]
    public async Task Giving_a_sensitive_role_raises_a_request_and_changes_nothing()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        MakeSensitive(Roles.HeadOfRnD);
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.HeadOfRnD, null, actorId, Roles.HeadOfPmo, null), default);

        result.Data!.RoleAwaitingApproval.Should().Be(Roles.HeadOfRnD);
        engineer.Role.Should().Be(Roles.Engineer);
        _requests.Verify(r => r.AddAsync(It.Is<RoleAssignmentRequest>(q =>
            q.TargetEngineerId == engineer.Id && q.RequestedById == actorId), default), Times.Once);
        _roleAssignments.Verify(r => r.EnsureAssignedAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()), Times.Never);
        _realtime.Verify(r => r.SendRoleChangedAsync(It.IsAny<Guid>(), default), Times.Never);
    }

    [Fact]
    public async Task Asking_again_while_a_request_is_waiting_does_not_raise_a_second_one()
    {
        var engineer = SeedEngineer(Roles.Engineer);
        MakeSensitive(Roles.HeadOfRnD);
        _requests.Setup(r => r.GetPendingAsync(engineer.Id, Roles.HeadOfRnD, default))
            .ReturnsAsync(RoleAssignmentRequest.Create(engineer.Id, Roles.HeadOfRnD, null, Guid.NewGuid()));

        await CreateHandler().Handle(
            new GiveRoleCommand(engineer.Id, Roles.HeadOfRnD, null, Guid.NewGuid(), Roles.HeadOfPmo, null), default);

        _requests.Verify(r => r.AddAsync(It.IsAny<RoleAssignmentRequest>(), default), Times.Never);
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
        _roleAccess.Setup(r => r.ResolveAsync(headId, default))
            .ReturnsAsync(new Dictionary<string, Scope> { ["roles.assign"] = Scope.Department });

        var result = await CreateHandler().Handle(new GiveRoleCommand(engineer.Id, Roles.TeamLead, null, headId, Roles.HeadOfRnD, null), default);

        result.ErrorCode.Should().Be("FORBIDDEN");
        engineer.Role.Should().Be(targetRole);
    }
}
