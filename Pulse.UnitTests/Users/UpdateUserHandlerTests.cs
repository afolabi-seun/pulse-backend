using Pulse.Application.Notifications;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Users.Commands;
using Pulse.Domain.Engineers;
using FluentAssertions;
using Moq;

namespace Pulse.UnitTests.Users;

// RB-04: role changes moved to their own commands - see GiveRoleHandlerTests/RemoveRoleHandlerTests
// for the coverage this file used to carry (push-on-change, no-op-on-same-role, invalid-role-rejected).
public class UpdateUserHandlerTests
{
    private readonly Mock<IEngineerRepository> _engineers = new();
    private readonly Mock<ITeamRepository> _teams = new();
    private readonly Mock<IAuditLogRepository> _audit = new();

    private UpdateUserHandler CreateHandler() => new(_engineers.Object, _teams.Object, _audit.Object,
        new Mock<IRoleRepository>().Object, Assignments(), new Mock<IRoleAssignmentRequestRepository>().Object,
        new Pulse.Application.RoleManagement.RoleAssignmentRequestNotifier(
            _engineers.Object, new Mock<IRoleRepository>().Object, new Mock<INotificationDispatcher>().Object, new Mock<IAppSettings>().Object), OrganisationWide());

    private static IRoleAccessResolver OrganisationWide()
    {
        var access = new Mock<IRoleAccessResolver>();
        access.Setup(a => a.ResolveAsync(It.IsAny<Guid>(), default)).ReturnsAsync(
            new Dictionary<string, Pulse.Domain.Permissions.Scope> { ["users.manage"] = Pulse.Domain.Permissions.Scope.Organisation });
        return access.Object;
    }

    private static IRoleAssignmentSync Assignments()
    {
        var sync = new Mock<IRoleAssignmentSync>();
        sync.Setup(s => s.ListActiveAsync(It.IsAny<Guid>(), default)).ReturnsAsync(Array.Empty<RoleAssignmentDetail>());
        return sync.Object;
    }

    private Engineer SeedEngineer(string role = Roles.Engineer)
    {
        var engineer = Engineer.Create("Dana Dev", "dana@pulse.io", "hash", role, 20, 14);
        _engineers.Setup(r => r.GetByIdAsync(engineer.Id, default)).ReturnsAsync(engineer);
        return engineer;
    }

    [Fact]
    public async Task Deactivating_an_active_engineer_logs_and_saves()
    {
        var engineer = SeedEngineer();
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new UpdateUserCommand(engineer.Id, false, null, null, null, null, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        engineer.IsActive.Should().BeFalse();
        _audit.Verify(a => a.LogAsync("USER_DEACTIVATED", actorId, It.IsAny<string?>(), It.IsAny<string>(), default), Times.Once);
        _engineers.Verify(e => e.SaveChangesAsync(default), Times.Once);
    }

    [Fact]
    public async Task Reactivating_an_inactive_engineer_logs_and_saves()
    {
        var engineer = SeedEngineer();
        engineer.Deactivate();
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new UpdateUserCommand(engineer.Id, true, null, null, null, null, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeTrue();
        engineer.IsActive.Should().BeTrue();
        _audit.Verify(a => a.LogAsync("USER_REACTIVATED", actorId, It.IsAny<string?>(), It.IsAny<string>(), default), Times.Once);
    }

    [Fact]
    public async Task Setting_is_qa_without_a_discipline_fails()
    {
        var engineer = SeedEngineer();
        var actorId = Guid.NewGuid();

        var result = await CreateHandler().Handle(
            new UpdateUserCommand(engineer.Id, null, null, null, true, null, actorId, Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("BUSINESS_RULE_VIOLATION");
        _engineers.Verify(e => e.SaveChangesAsync(default), Times.Never);
    }

    [Fact]
    public async Task Returns_NOT_FOUND_for_an_unknown_user()
    {
        _engineers.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), default)).ReturnsAsync((Engineer?)null);

        var result = await CreateHandler().Handle(
            new UpdateUserCommand(Guid.NewGuid(), true, null, null, null, null, Guid.NewGuid(), Roles.HeadOfPmo, null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("NOT_FOUND");
    }
}
