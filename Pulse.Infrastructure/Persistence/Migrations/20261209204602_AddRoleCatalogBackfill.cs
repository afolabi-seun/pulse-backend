using System.Text;
using Pulse.Application.Auth;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Gives every organization that existed before this port its own starter roles and permission
    /// grants (RoleCatalogSeed) — organizations created after this point get the same thing from
    /// CreateOrganizationHandler instead. Set-based (one INSERT..SELECT per table, cross-joined with
    /// every organization), not a per-org procedural loop — simpler, and scales to however many
    /// organizations exist, including zero. Idempotent (ON CONFLICT DO NOTHING on both tables' unique
    /// indexes), same discipline as every one of Cadence's own data-seed migrations: safe to re-run,
    /// and safe if an org was already seeded some other way before this ran.
    ///
    /// Built from RoleCatalogSeed directly (the same in-assembly data CreateOrganizationHandler
    /// reads) rather than literal SQL hand-copied from it, so there is exactly one place this data
    /// lives.
    /// </summary>
    public partial class AddRoleCatalogBackfill : Migration
    {
        private static string SqlString(string value) => $"'{value.Replace("'", "''")}'";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var roleRows = new StringBuilder();
            var grantRows = new StringBuilder();

            foreach (var role in RoleCatalogSeed.Roles)
            {
                if (roleRows.Length > 0) roleRows.Append(", ");
                roleRows.Append(
                    $"({SqlString(role.Name)}, {SqlString(role.Description ?? string.Empty)}, " +
                    $"{role.IsStarterRole.ToString().ToLowerInvariant()}, {role.AssignableByDepartmentHeads.ToString().ToLowerInvariant()})");

                foreach (var grant in role.Grants)
                {
                    if (grantRows.Length > 0) grantRows.Append(", ");
                    grantRows.Append($"({SqlString(role.Name)}, {SqlString(grant.PermissionKey)}, {SqlString(grant.Scope.ToString())})");
                }
            }

            migrationBuilder.Sql($@"
                insert into roles (id, organization_id, name, description, is_starter_role, is_active, assignable_by_department_heads, created_at)
                select gen_random_uuid(), o.id, v.name, v.description, v.is_starter_role, true, v.assignable_by_department_heads, now()
                from organizations o
                cross join (values {roleRows}) as v(name, description, is_starter_role, assignable_by_department_heads)
                on conflict (organization_id, name) do nothing;");

            migrationBuilder.Sql($@"
                insert into role_permissions (id, role_id, permission_key, scope)
                select gen_random_uuid(), r.id, v.permission_key, v.scope
                from roles r
                join (values {grantRows}) as v(role_name, permission_key, scope) on r.name = v.role_name
                on conflict (role_id, permission_key) do nothing;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only undoes what this migration itself could have added — a starter role a tenant has since
            // edited stays (IsStarterRole no longer implies "exactly RoleCatalogSeed's own definition").
            migrationBuilder.Sql("delete from roles where is_starter_role = true;");
        }
    }
}
