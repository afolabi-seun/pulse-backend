using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// RBAC port, Phase 2 (first real cutover): proves IRoleAssignmentSync/IRoleAccessResolver work
/// end-to-end against a real seeded engineer, and that CheckInsController.SubmitCheckIn — the first
/// endpoint cut over to [RequiresPermission] — still works for every role now that it's gated
/// (checkins.submit is seeded to all 17 starter roles, so nobody should be newly locked out).
/// </summary>
[Collection("Integration")]
public class RoleAssignmentSyncTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public RoleAssignmentSyncTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Theory]
    [InlineData(Roles.Engineer)]
    [InlineData(Roles.HeadOfPmo)]
    [InlineData(Roles.Executive)]
    [InlineData("leadership")]
    [InlineData("operating_executive")]
    public async Task Seeding_an_engineer_gives_it_a_working_checkins_submit_grant(string role)
    {
        var engineer = await SeedEngineerAsync($"ras_{role}_{Guid.NewGuid():N}@pulse.io", role);

        using var scope = Factory.Services.CreateScope();
        var resolver = scope.ServiceProvider.GetRequiredService<IRoleAccessResolver>();
        var resolved = await resolver.ResolveAsync(engineer.Id);

        resolved.Should().ContainKey("checkins.submit", $"role '{role}' is seeded with checkins.submit for every starter role");
    }

    [Fact]
    public async Task SubmitCheckIn_still_succeeds_now_that_its_gated_by_RequiresPermission()
    {
        var email = $"ras_checkin_{Guid.NewGuid():N}@pulse.io";
        await SeedEngineerAsync(email);
        var client = await AuthenticatedClientAsync(email);

        var response = await client.PostAsJsonAsync("/api/v1/check-ins", new
        {
            date = DateOnly.FromDateTime(DateTime.UtcNow),
            completed = "Wrote tests",
            plannedNext = "Review",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Giving_a_second_role_adds_it_alongside_the_existing_one_rather_than_replacing_it()
    {
        // RB-04: role changes no longer go through PATCH /users/{id} (that field was removed - see
        // GiveRoleCommand/RemoveRoleCommand) - EnsureAssignedAsync itself is purely additive now.
        var email = $"ras_rolechange_{Guid.NewGuid():N}@pulse.io";
        var engineer = await SeedEngineerAsync(email, Roles.Engineer);
        var pmo = await SeedEngineerAsync($"ras_pmo_{Guid.NewGuid():N}@pulse.io", Roles.HeadOfPmo);
        var client = await AuthenticatedClientAsync(pmo.Email);

        var response = await client.PostAsJsonAsync($"/api/v1/users/{engineer.Id}/roles", new { role = Roles.TeamLead });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
        var assignments = await db.RoleAssignments.Where(a => a.EngineerId == engineer.Id).ToListAsync();

        assignments.Should().HaveCount(2, "giving a new role is additive - the original Engineer assignment is untouched");
        assignments.Should().OnlyContain(a => a.EndDate == null, "both roles are active at once, neither superseded");
    }

    [Fact]
    public async Task Every_pre_existing_engineer_gets_a_role_assignment_matching_its_current_role()
    {
        // Proves BackfillRoleAssignmentsFromEngineerRole's real effect: SeedEngineerAsync itself calls
        // IRoleAssignmentSync (same as the live app would), so this instead checks the migration's own
        // claim directly against the scratch DB, the same way RoleCatalogBackfillTests does.
        await using var scratch = await ScratchDatabase.CreateAsync(Factory.ConnectionString);
        await scratch.MigrateToAsync("20261209212846_AddRoleAssignmentsRowLevelSecurity");

        // Not InsertRowsAsync: its generic filler gives engineers a random organization_id, which
        // violates the FK to organizations — this needs a real org (the pre-seeded default) and a
        // real role name for the backfill to have anything to match against.
        await using (var seedConn = new Npgsql.NpgsqlConnection(scratch.ConnectionString))
        {
            await seedConn.OpenAsync();
            await using var seed = seedConn.CreateCommand();
            seed.CommandText = $"""
                insert into engineers (id, organization_id, name, email, password_hash, role, baseline_points,
                    baseline_cycle_days, is_qa, is_active, failed_login_attempts, created_at)
                values (gen_random_uuid(), '{Pulse.Domain.Organizations.Organization.DefaultId}', 'Backfill Check',
                    'backfill_check@pulse.io', 'x', 'engineer', 10, 14, false, true, 0, now())
                """;
            await seed.ExecuteNonQueryAsync();
        }

        await scratch.MigrateToAsync("20261209212853_BackfillRoleAssignmentsFromEngineerRole");

        await using var conn = new Npgsql.NpgsqlConnection(scratch.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select count(*) from role_assignments a
            join engineers e on e.id = a.engineer_id
            join roles r on r.id = a.role_id
            where r.name = e.role and r.organization_id = e.organization_id
            """;
        var matched = (long)(await cmd.ExecuteScalarAsync())!;

        matched.Should().Be(1, "the one pre-existing engineer must get a role_assignment pointing at its own org's matching role");
    }
}
