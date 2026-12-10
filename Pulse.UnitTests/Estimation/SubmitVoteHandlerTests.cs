using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Estimation.Commands;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using Pulse.Domain.Tasks;
using FluentAssertions;
using Moq;

namespace Pulse.UnitTests.Estimation;

public class SubmitVoteHandlerTests
{
    private readonly Mock<IEstimationRepository> _estimation = new();
    private readonly Mock<IProjectAccessPolicy> _access = new();
    private readonly Mock<IRoleAccessResolver> _roleAccess = new();

    public SubmitVoteHandlerTests()
    {
        _roleAccess
            .Setup(r => r.ResolveAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, Scope>());
        _access
            .Setup(a => a.CanAccessTaskAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Scope?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    private SubmitVoteHandler CreateHandler() => new(_estimation.Object, _access.Object, _roleAccess.Object);

    [Fact]
    public async Task Rejects_an_invalid_point_value()
    {
        var result = await CreateHandler().Handle(
            new SubmitVoteCommand(Guid.NewGuid(), Guid.NewGuid(), 4, Roles.Engineer), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("INVALID_POINTS");
    }

    [Fact]
    public async Task Returns_FORBIDDEN_when_the_actor_cannot_access_the_task()
    {
        var taskId = Guid.NewGuid();
        _access
            .Setup(a => a.CanAccessTaskAsync(taskId, It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Scope?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await CreateHandler().Handle(
            new SubmitVoteCommand(taskId, Guid.NewGuid(), 5, Roles.Engineer), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task Creates_a_new_session_and_records_the_first_vote()
    {
        var taskId = Guid.NewGuid();
        var voterId = Guid.NewGuid();
        _estimation.Setup(e => e.GetSessionAsync(taskId, default)).ReturnsAsync((TaskEstimationSession?)null);
        _estimation.Setup(e => e.GetVoteAsync(taskId, voterId, default)).ReturnsAsync((TaskEstimationVote?)null);

        var result = await CreateHandler().Handle(
            new SubmitVoteCommand(taskId, voterId, 5, Roles.Engineer), default);

        result.IsSuccess.Should().BeTrue();
        _estimation.Verify(e => e.AddSessionAsync(It.Is<TaskEstimationSession>(s => s.TaskId == taskId), default), Times.Once);
        _estimation.Verify(e => e.AddVoteAsync(It.Is<TaskEstimationVote>(v => v.TaskId == taskId && v.VoterId == voterId && v.Points == 5), default), Times.Once);
    }

    [Fact]
    public async Task Updates_an_existing_vote_instead_of_adding_a_new_one()
    {
        var taskId = Guid.NewGuid();
        var voterId = Guid.NewGuid();
        var session = TaskEstimationSession.Create(taskId);
        var existingVote = TaskEstimationVote.Create(taskId, voterId, 3);
        _estimation.Setup(e => e.GetSessionAsync(taskId, default)).ReturnsAsync(session);
        _estimation.Setup(e => e.GetVoteAsync(taskId, voterId, default)).ReturnsAsync(existingVote);

        var result = await CreateHandler().Handle(
            new SubmitVoteCommand(taskId, voterId, 8, Roles.Engineer), default);

        result.IsSuccess.Should().BeTrue();
        existingVote.Points.Should().Be(8);
        _estimation.Verify(e => e.AddVoteAsync(It.IsAny<TaskEstimationVote>(), default), Times.Never);
    }

    [Fact]
    public async Task Rejects_a_vote_once_the_session_is_revealed()
    {
        var taskId = Guid.NewGuid();
        var session = TaskEstimationSession.Create(taskId);
        session.Reveal();
        _estimation.Setup(e => e.GetSessionAsync(taskId, default)).ReturnsAsync(session);

        var result = await CreateHandler().Handle(
            new SubmitVoteCommand(taskId, Guid.NewGuid(), 5, Roles.Engineer), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("SESSION_REVEALED");
    }
}
