using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Gives every pre-existing engineer a RoleAssignment matching their current Engineer.Role, within
    /// their own organization — from this point on, IRoleAssignmentSync keeps it in step on every
    /// create/role-change; engineers created after this migration get theirs from that mechanism
    /// instead. Idempotent (skips any engineer who already has an active assignment), so safe to
    /// re-run and safe if an engineer was already assigned some other way before this ran.
    /// </summary>
    public partial class BackfillRoleAssignmentsFromEngineerRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                insert into role_assignments (id, engineer_id, role_id, end_date, assigned_by_id, created_at)
                select gen_random_uuid(), e.id, r.id, null, null, now()
                from engineers e
                join roles r on r.organization_id = e.organization_id and r.name = e.role and r.is_active
                where not exists (
                    select 1 from role_assignments a
                    where a.engineer_id = e.id and (a.end_date is null or a.end_date >= current_date)
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("delete from role_assignments where assigned_by_id is null and end_date is null;");
        }
    }
}
