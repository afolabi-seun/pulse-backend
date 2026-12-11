using Npgsql;
using Pulse.Application.Auth;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Pulse.IntegrationTests.Organizations;

/// <summary>
/// RBAC port: AddRoleCatalogBackfill gives every organization that existed before this port its own
/// starter roles and permission grants — organizations created after it instead get them from
/// CreateOrganizationHandler (see OperatorTests.Creating_an_organization_seeds_its_own_starter_roles_
/// and_permission_grants). Uses ScratchDatabase the same way OrganizationsMigrationTests does: stop
/// the schema right before the migration under test, insert rows the way they existed then, migrate
/// forward, check what happened.
/// </summary>
[Collection("Integration")]
public class RoleCatalogBackfillTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    private const string MigrationBefore = "20261209204520_AddRoleManagementRowLevelSecurity";
    private const string MigrationUnderTest = "20261209204602_AddRoleCatalogBackfill";

    public RoleCatalogBackfillTests(PulseWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task Every_pre_existing_organization_gets_its_own_full_starter_role_set()
    {
        await using var scratch = await ScratchDatabase.CreateAsync(Factory.ConnectionString);
        await scratch.MigrateToAsync(MigrationBefore);
        await scratch.InsertRowsAsync("organizations", count: 3);

        await scratch.MigrateToAsync(MigrationUnderTest);

        await using var conn = new NpgsqlConnection(scratch.ConnectionString);
        await conn.OpenAsync();

        // Not hardcoded to 3: the schema already seeds one default organization before any test
        // inserts run (AddOrganizations), so the real total is "however many organizations exist."
        long orgCount;
        await using (var orgCountCmd = conn.CreateCommand())
        {
            orgCountCmd.CommandText = "select count(*) from organizations";
            orgCount = (long)(await orgCountCmd.ExecuteScalarAsync())!;
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "select organization_id, count(*) from roles group by organization_id";
            var countsByOrg = new Dictionary<Guid, long>();
            await using (var reader = await cmd.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    countsByOrg[reader.GetGuid(0)] = reader.GetInt64(1);

            countsByOrg.Should().HaveCount((int)orgCount, "every pre-existing organization must get its own role rows");
            countsByOrg.Values.Should().OnlyContain(c => c == RoleCatalogSeed.Roles.Count,
                "each organization must get the full starter role set, not a partial one");
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "select count(*) from role_permissions";
            var total = (long)(await cmd.ExecuteScalarAsync())!;
            var expectedPerOrg = RoleCatalogSeed.Roles.Sum(r => r.Grants.Count);
            total.Should().Be(expectedPerOrg * orgCount, "each organization must get the full set of permission grants");
        }
    }

    [Fact]
    public async Task An_organization_already_seeded_by_CreateOrganizationHandler_is_left_untouched()
    {
        // The realistic case ON CONFLICT DO NOTHING protects against: an org created by the app
        // (CreateOrganizationHandler, which seeds its own starter roles) between this migration being
        // written and it actually running — the backfill must not double-insert or fail for it.
        await using var scratch = await ScratchDatabase.CreateAsync(Factory.ConnectionString);
        await scratch.MigrateToAsync(MigrationBefore);
        await scratch.InsertRowsAsync("organizations", count: 1);

        Guid orgId;
        await using (var conn = new NpgsqlConnection(scratch.ConnectionString))
        {
            await conn.OpenAsync();
            await using (var orgCmd = conn.CreateCommand())
            {
                orgCmd.CommandText = "select id from organizations limit 1";
                orgId = (Guid)(await orgCmd.ExecuteScalarAsync())!;
            }

            var firstRole = RoleCatalogSeed.Roles[0];
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                insert into roles (id, organization_id, name, description, is_starter_role, is_active, assignable_by_department_heads, created_at)
                values (gen_random_uuid(), @org, @name, @description, true, true, @assignable, now())
                """;
            cmd.Parameters.AddWithValue("org", orgId);
            cmd.Parameters.AddWithValue("name", firstRole.Name);
            cmd.Parameters.AddWithValue("description", (object?)firstRole.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("assignable", firstRole.AssignableByDepartmentHeads);
            await cmd.ExecuteNonQueryAsync();
        }

        await scratch.MigrateToAsync(MigrationUnderTest);

        await using var check = new NpgsqlConnection(scratch.ConnectionString);
        await check.OpenAsync();
        await using var countCmd = check.CreateCommand();
        countCmd.CommandText = "select count(*) from roles where organization_id = @org";
        countCmd.Parameters.AddWithValue("org", orgId);
        var count = (long)(await countCmd.ExecuteScalarAsync())!;

        count.Should().Be(RoleCatalogSeed.Roles.Count,
            "the pre-existing role must be left alone (ON CONFLICT DO NOTHING), not duplicated");
    }
}
