using Pulse.Application.Alerts;
using Pulse.Application.Alerts.Commands;
using Pulse.Application.Automations.Commands;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Alerts;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: proves the alerts.manage/automations.manage seed (team_lead at Team scope,
/// the 9 "unrestricted" roles at Organisation scope — see RoleCatalogSeed.cs) matches
/// CreateAlertRuleHandler's and CreateAutomationRuleHandler's own real Team-targeting restriction: a
/// plain Team Lead may only target their own led team; every Organisation-scoped role may target any
/// team, including one wholly unrelated to them.
///
/// Mirrors the shape of Cadence's own parity coverage for these two keys (a resolver-vs-capability
/// Theory in RoleAccessResolverParityTests.cs) but proves it directly against the real handlers'
/// behavior instead, matching this session's established Pulse convention
/// (ListTasksRosterFilterRoleSeedParityTests, ReportsViewRoleSeedParityTests).
/// </summary>
[Collection("Integration")]
public class AlertsAutomationsManageRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public AlertsAutomationsManageRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] UnrestrictedRoles =
    [
        Roles.ProductManager, Roles.ProjectManager,
        Roles.HeadOfRnD, Roles.HeadOfProduct, Roles.HeadOfDesign, Roles.HeadOfPmo,
        Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps,
    ];

    public static IEnumerable<object[]> UnrestrictedRoleData() => UnrestrictedRoles.Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(UnrestrictedRoleData))]
    public async Task Unrestricted_role_can_create_an_alert_rule_for_a_wholly_unrelated_team(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var actor = await SeedEngineerAsync($"parity_alerts_{role}@pulse.io", role);
        var strangerTeam = await SeedTeamAsync($"Alerts Stranger Team {role}", department: "Stranger Dept");

        var result = await CreateAlertRuleHandler(scope).Handle(new CreateAlertRuleCommand(
            "Rule", AlertMetric.BlockerCount, AlertScopeType.Team, strangerTeam.Id,
            AlertComparator.GreaterThan, 5, true, false, actor.Id, role), default);

        result.IsSuccess.Should().BeTrue($"role '{role}' is Organisation-scoped for alerts.manage and should reach any team");
    }

    [Theory]
    [MemberData(nameof(UnrestrictedRoleData))]
    public async Task Unrestricted_role_can_create_an_automation_rule_for_a_wholly_unrelated_team(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var actor = await SeedEngineerAsync($"parity_automations_{role}@pulse.io", role);
        var strangerTeam = await SeedTeamAsync($"Automations Stranger Team {role}", teamLeadId: Guid.NewGuid(), department: "Stranger Dept");

        var result = await CreateAutomationRuleHandler(scope).Handle(
            new CreateAutomationRuleCommand("Rule", strangerTeam.Id, 5, actor.Id, role), default);

        result.IsSuccess.Should().BeTrue($"role '{role}' is Organisation-scoped for automations.manage and should reach any team");
    }

    [Fact]
    public async Task TeamLead_cannot_create_an_alert_rule_for_a_team_they_do_not_lead()
    {
        using var scope = Factory.Services.CreateScope();
        var actor = await SeedEngineerAsync("parity_alerts_team_lead_stranger@pulse.io", Roles.TeamLead);
        var strangerTeam = await SeedTeamAsync("Alerts Stranger Team for TeamLead", department: "Stranger Dept");

        var result = await CreateAlertRuleHandler(scope).Handle(new CreateAlertRuleCommand(
            "Rule", AlertMetric.BlockerCount, AlertScopeType.Team, strangerTeam.Id,
            AlertComparator.GreaterThan, 5, true, false, actor.Id, Roles.TeamLead), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task TeamLead_can_create_an_alert_rule_for_their_own_led_team()
    {
        using var scope = Factory.Services.CreateScope();
        var actor = await SeedEngineerAsync("parity_alerts_team_lead_own@pulse.io", Roles.TeamLead);
        var ledTeam = await SeedTeamAsync("Alerts Led Team", teamLeadId: actor.Id, department: "Actor Dept");
        await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);

        var result = await CreateAlertRuleHandler(scope).Handle(new CreateAlertRuleCommand(
            "Rule", AlertMetric.BlockerCount, AlertScopeType.Team, ledTeam.Id,
            AlertComparator.GreaterThan, 5, true, false, actor.Id, Roles.TeamLead), default);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task TeamLead_cannot_create_an_automation_rule_for_a_team_they_do_not_lead()
    {
        using var scope = Factory.Services.CreateScope();
        var actor = await SeedEngineerAsync("parity_automations_team_lead_stranger@pulse.io", Roles.TeamLead);
        var strangerTeam = await SeedTeamAsync("Automations Stranger Team for TeamLead", teamLeadId: Guid.NewGuid(), department: "Stranger Dept");

        var result = await CreateAutomationRuleHandler(scope).Handle(
            new CreateAutomationRuleCommand("Rule", strangerTeam.Id, 5, actor.Id, Roles.TeamLead), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task TeamLead_can_create_an_automation_rule_for_their_own_led_team()
    {
        using var scope = Factory.Services.CreateScope();
        var actor = await SeedEngineerAsync("parity_automations_team_lead_own@pulse.io", Roles.TeamLead);
        var ledTeam = await SeedTeamAsync("Automations Led Team", teamLeadId: actor.Id, department: "Actor Dept");
        await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);

        var result = await CreateAutomationRuleHandler(scope).Handle(
            new CreateAutomationRuleCommand("Rule", ledTeam.Id, 5, actor.Id, Roles.TeamLead), default);

        result.IsSuccess.Should().BeTrue();
    }

    private static CreateAlertRuleHandler CreateAlertRuleHandler(IServiceScope scope) => new(
        scope.ServiceProvider.GetRequiredService<IAlertRuleRepository>(),
        scope.ServiceProvider.GetRequiredService<ITeamRepository>(),
        scope.ServiceProvider.GetRequiredService<IProjectRepository>(),
        scope.ServiceProvider.GetRequiredService<IProjectAccessPolicy>(),
        scope.ServiceProvider.GetRequiredService<ICurrentUserService>(),
        scope.ServiceProvider.GetRequiredService<ISlackInstallationRepository>(),
        scope.ServiceProvider.GetRequiredService<IGoogleChatSpaceRepository>(),
        scope.ServiceProvider.GetRequiredService<IRoleAccessResolver>());

    private static CreateAutomationRuleHandler CreateAutomationRuleHandler(IServiceScope scope) => new(
        scope.ServiceProvider.GetRequiredService<IAutomationRuleRepository>(),
        scope.ServiceProvider.GetRequiredService<ITeamRepository>(),
        scope.ServiceProvider.GetRequiredService<IRoleAccessResolver>());
}
