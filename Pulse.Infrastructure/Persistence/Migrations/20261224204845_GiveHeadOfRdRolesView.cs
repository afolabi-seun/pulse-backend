using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <summary>The Head of R&amp;D holds roles.manage, so can create and edit roles, but could not open the Roles screen to do it.
    /// Gives their role roles.view at Organisation scope.</summary>
    public partial class GiveHeadOfRdRolesView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                insert into role_permissions (id, role_id, permission_key, scope)
                select gen_random_uuid(), r.id, 'roles.view', 'Organisation'
                from roles r
                where r.name = 'head_of_rd'
                  and not exists (select 1 from role_permissions p where p.role_id = r.id and p.permission_key = 'roles.view');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                delete from role_permissions
                where permission_key = 'roles.view' and scope = 'Organisation'
                  and role_id in (select id from roles where name = 'head_of_rd');
                """);
        }
    }
}
