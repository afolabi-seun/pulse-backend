using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// RBAC port, Phase 2 (RB-20) wave 1: Phase 1's RoleCatalogSeed copied Cadence's teams.create/
    /// teams.edit grants verbatim, including Department-scope rows for 5 non-global department heads
    /// (head_of_rd/design/functional/core_banking/infra_devops) and head_of_product's teams.edit —
    /// but Pulse's REAL gates (CapabilityRegistry.TeamCreatorOrAbove/PmoOnly) have no department
    /// confinement concept at all and never admitted those roles to begin with. Checked directly
    /// against TeamsController before any cutover — this corrects the seed to match Pulse's actual
    /// pre-existing behavior (not Cadence's), same discipline as AddRolesViewPermissionSeed's
    /// import.users fix in reverse: there the catalog was too narrow for the real data; here the
    /// SEED was too wide for the real code. Set-based (no per-organization loop needed): applies
    /// identically across however many organizations exist, since it only matches on permission_key
    /// and scope, not organization_id.
    /// </summary>
    public partial class CorrectTeamsCreateEditPermissionSeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                delete from role_permissions
                where permission_key in ('teams.create', 'teams.edit') and scope = 'Department';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                insert into role_permissions (id, role_id, permission_key, scope)
                select gen_random_uuid(), r.id, v.permission_key, 'Department'
                from roles r
                join (values
                    ('head_of_rd', 'teams.create'), ('head_of_rd', 'teams.edit'),
                    ('head_of_product', 'teams.edit'),
                    ('head_of_design', 'teams.create'), ('head_of_design', 'teams.edit'),
                    ('head_of_functional', 'teams.create'), ('head_of_functional', 'teams.edit'),
                    ('head_of_core_banking', 'teams.create'), ('head_of_core_banking', 'teams.edit'),
                    ('head_of_infra_devops', 'teams.create'), ('head_of_infra_devops', 'teams.edit')
                ) as v(role_name, permission_key) on r.name = v.role_name
                on conflict (role_id, permission_key) do nothing;
                """);
        }
    }
}
