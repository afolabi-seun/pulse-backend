using Pulse.Application.Auth;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Overwork;
using Pulse.Application.Reports.Commands;
using Pulse.Application.Reports.Queries;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2: reports.weekly.view/reports.weekly.edit cut over for WeeklyReportAssembler's
/// ResolveTeamAsync/AuthorizeWriteAsync, whose signatures changed in place (role-based →
/// Scope?-based) since both are internal static helpers with no other consumer besides the 3 real
/// Pulse handlers (GetWeeklyReportHandler, SaveWeeklyReportDraftHandler, SubmitWeeklyReportHandler —
/// the latter sharing AuthorizeWriteAsync with SaveWeeklyReportDraftHandler, so proven once here).
/// Both catalog entries and the full seed already existed in Pulse from the Phase 1 snapshot — no
/// migration needed.
///
/// A completely unrelated team — the actor has no relationship to it at all — is the worst case for
/// both view and edit: a role with Organisation access succeeds anyway; a role with Team or
/// Department access is turned away from the stranger team but still succeeds against its own
/// realm's team (its own team for TeamLead/ProductManager/ProjectManager — the own-team mechanic,
/// same as time.view — or a second team in its own department for the five remaining heads). Pulse
/// never received Cadence's later "a team lead can lead multiple teams" generalization for this
/// assembler, so TeamLead here is still scoped to its plain Engineer.TeamId, not a led-team concept.
///
/// Checked roles are TeamLeadOrAbove plus operating_executive (a dormant Directives v2 role, seeded
/// since Phase 1 — no Pulse Engineer can hold it yet). Engineer/Designer/Executive/HR/Accountant/
/// leadership have no access to either endpoint today.
/// </summary>
[Collection("Integration")]
public class ReportsWeeklyRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public ReportsWeeklyRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static IEnumerable<string> ReachableRoles() =>
        CapabilityRegistry.All[CapabilityRegistry.TeamLeadOrAbove].AllowedRoles
            .Append("operating_executive");

    [Fact]
    public async Task Role_permissions_grants_scopes_for_reports_weekly_view_that_exactly_match_what_the_real_handler_filters()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in ReachableRoles())
        {
            var (seesOwn, seesStranger) = await ViewVisibilityAsync(role);
            seesOwn.Should().BeTrue($"role '{role}' should always view its own realm's weekly report");
            if (seesStranger)
                organisationRoles.Add(role);
            else
                restrictedRoles.Add(role);
        }

        var seededOrganisationRoles = await RolesGrantedScopeAsync("reports.weekly.view", "Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("reports.weekly.view", "Team"))
            .Union(await RolesGrantedScopeAsync("reports.weekly.view", "Department"));

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' reports.weekly.view seed must match exactly the roles that read an unrelated team's weekly report");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' reports.weekly.view seed must match exactly the roles restricted to their own realm's weekly report");
    }

    [Fact]
    public async Task Role_permissions_grants_scopes_for_reports_weekly_edit_that_exactly_match_what_the_real_handler_filters()
    {
        var organisationRoles = new HashSet<string>();
        var restrictedRoles = new HashSet<string>();
        foreach (var role in ReachableRoles())
        {
            var (editsOwn, editsStranger) = await EditVisibilityAsync(role);
            if (editsStranger)
                organisationRoles.Add(role);
            else if (editsOwn)
                restrictedRoles.Add(role);
        }

        var seededOrganisationRoles = await RolesGrantedScopeAsync("reports.weekly.edit", "Organisation");
        var seededRestrictedRoles = (await RolesGrantedScopeAsync("reports.weekly.edit", "Team"))
            .Union(await RolesGrantedScopeAsync("reports.weekly.edit", "Department"));

        seededOrganisationRoles.Should().BeEquivalentTo(organisationRoles,
            "role_permissions' reports.weekly.edit seed must match exactly the roles that edit an unrelated team's weekly report");
        seededRestrictedRoles.Should().BeEquivalentTo(restrictedRoles,
            "role_permissions' reports.weekly.edit seed must match exactly the roles restricted to editing their own realm's weekly report");
    }

    [Fact]
    public async Task No_role_is_seeded_with_any_scope_other_than_Organisation_Team_or_Department_for_either_permission()
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select distinct permission_key, scope from role_permissions
            where permission_key in ('reports.weekly.view', 'reports.weekly.edit')
              and scope not in ('Organisation', 'Team', 'Department')
            """;
        await using var reader = await cmd.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeFalse("only Organisation, Team and Department rows are seeded for either permission");
    }

    /// <summary>Returns (views its own realm's report, views a wholly unrelated team's report).</summary>
    private async Task<(bool SeesOwn, bool SeesStranger)> ViewVisibilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var actorTeam = await SeedTeamAsync($"Actor Team {role}", department: "Actor Dept");
        var actor = await SeedEngineerAsync($"parity_view_{role}@pulse.io", role);
        await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);

        var strangerTeam = await SeedTeamAsync($"Stranger Team {role}", department: "Stranger Dept");

        var handler = new GetWeeklyReportHandler(
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<ICheckInRepository>(),
            sp.GetRequiredService<ITimeEntryRepository>(),
            sp.GetRequiredService<IWeeklyReportRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<EngineerWorkloadAssessor>(),
            sp.GetRequiredService<OverworkThresholds>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var ownResult = await handler.Handle(new GetWeeklyReportQuery(actor.Id, role, actorTeam.Id), default);
        var strangerResult = await handler.Handle(new GetWeeklyReportQuery(actor.Id, role, strangerTeam.Id), default);
        return (ownResult.IsSuccess, strangerResult.IsSuccess);
    }

    /// <summary>Returns (edits its own realm's report, edits a wholly unrelated team's report).</summary>
    private async Task<(bool EditsOwn, bool EditsStranger)> EditVisibilityAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var actorTeam = await SeedTeamAsync($"Actor Edit Team {role}", department: "Actor Dept");
        var actor = await SeedEngineerAsync($"parity_edit_{role}@pulse.io", role);
        await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);

        var strangerTeam = await SeedTeamAsync($"Stranger Edit Team {role}", department: "Stranger Dept");

        var handler = new SaveWeeklyReportDraftHandler(
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<ICheckInRepository>(),
            sp.GetRequiredService<ITimeEntryRepository>(),
            sp.GetRequiredService<IWeeklyReportRepository>(),
            sp.GetRequiredService<IProjectAccessPolicy>(),
            sp.GetRequiredService<EngineerWorkloadAssessor>(),
            sp.GetRequiredService<OverworkThresholds>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var ownResult = await handler.Handle(new SaveWeeklyReportDraftCommand(
            actor.Id, role, actorTeam.Id, DateOnly.FromDateTime(DateTime.UtcNow),
            "Summary", "Accomplishments", "Planned", "Resourcing"), default);
        var strangerResult = await handler.Handle(new SaveWeeklyReportDraftCommand(
            actor.Id, role, strangerTeam.Id, DateOnly.FromDateTime(DateTime.UtcNow),
            "Summary", "Accomplishments", "Planned", "Resourcing"), default);
        return (ownResult.IsSuccess, strangerResult.IsSuccess);
    }

    private async Task<HashSet<string>> RolesGrantedScopeAsync(string permissionKey, string scopeName)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select r.name from role_permissions rp
            join roles r on r.id = rp.role_id
            where rp.permission_key = @key and rp.scope = @scope
            """;
        cmd.Parameters.AddWithValue("key", permissionKey);
        cmd.Parameters.AddWithValue("scope", scopeName);
        await using var reader = await cmd.ExecuteReaderAsync();
        var result = new HashSet<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
