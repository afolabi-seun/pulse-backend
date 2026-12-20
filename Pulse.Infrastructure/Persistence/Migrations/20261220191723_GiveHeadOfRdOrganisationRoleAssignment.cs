using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <summary>The Head of R&amp;D may see every user, and give and remove roles across the whole organisation. Nobody can change their own
    /// role, and sensitive roles still need a second person.</summary>
    public partial class GiveHeadOfRdOrganisationRoleAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                update role_permissions set scope = 'Organisation'
                where permission_key in ('roles.assign', 'users.view') and scope = 'Department'
                  and role_id in (select id from roles where name = 'head_of_rd');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                update role_permissions set scope = 'Department'
                where permission_key in ('roles.assign', 'users.view') and scope = 'Organisation'
                  and role_id in (select id from roles where name = 'head_of_rd');
                """);
        }
    }
}
