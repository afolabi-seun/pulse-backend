using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <summary>Gives head_of_product roles.manage at Organisation scope, making three roles that can edit roles and decide
    /// sensitive permission requests. With only two, a request targeting either of them could never be approved.</summary>
    public partial class HeadOfProductManagesRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                insert into role_permissions (id, role_id, permission_key, scope)
                select gen_random_uuid(), r.id, 'roles.manage', 'Organisation'
                from roles r
                where r.name = 'head_of_product'
                  and not exists (select 1 from role_permissions p where p.role_id = r.id and p.permission_key = 'roles.manage');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                delete from role_permissions
                where permission_key = 'roles.manage' and scope = 'Organisation'
                  and role_id in (select id from roles where name = 'head_of_product');
                """);
        }
    }
}
