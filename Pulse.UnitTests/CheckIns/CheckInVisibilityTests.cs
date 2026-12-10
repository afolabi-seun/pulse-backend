using Pulse.Application.CheckIns;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.Domain.Permissions;
using FluentAssertions;
using Moq;

namespace Pulse.UnitTests.CheckIns;

public class CheckInVisibilityTests
{
    private readonly Mock<IEngineerRepository> _engineers = new();
    private readonly Mock<ITeamRepository> _teams = new();

    private Task<bool> CanView(Guid actor, Guid target, Scope? scope) =>
        CheckInVisibility.CanViewAsync(actor, target, scope, _engineers.Object, _teams.Object, default);

    [Fact]
    public async Task Organisation_scope_can_view_any_engineers_check_ins()
    {
        // No team, no repository setup: they must be allowed on scope alone, not by sharing a team.
        (await CanView(Guid.NewGuid(), Guid.NewGuid(), Scope.Organisation)).Should().BeTrue();
    }

    [Fact]
    public async Task No_scope_still_cannot_view_someone_elses_check_ins()
    {
        (await CanView(Guid.NewGuid(), Guid.NewGuid(), null)).Should().BeFalse();
    }

    [Fact]
    public async Task Team_scoped_actor_without_a_team_still_cannot_view_others()
    {
        var target = Engineer.Create("Target", "t@ex.com", "hash", Roles.Engineer, 10, 5);
        var lead = Engineer.Create("Lead", "l@ex.com", "hash", Roles.TeamLead, 10, 5);
        _engineers.Setup(r => r.GetByIdAsync(target.Id, default)).ReturnsAsync(target);
        _engineers.Setup(r => r.GetByIdAsync(lead.Id, default)).ReturnsAsync(lead);

        (await CanView(lead.Id, target.Id, Scope.Team)).Should().BeFalse();
    }
}
