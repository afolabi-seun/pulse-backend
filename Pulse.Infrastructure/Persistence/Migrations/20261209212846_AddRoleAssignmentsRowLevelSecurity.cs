using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// RBAC port: the organization boundary for role_assignments, same "through an engineer" pattern
    /// as refresh_tokens/notifications (engineers' own policy is org-only, so EXISTS means "same org").
    /// </summary>
    public partial class AddRoleAssignmentsRowLevelSecurity : Migration
    {
        private const string Table = "role_assignments";
        private const string Predicate = "exists (select 1 from public.engineers e where e.id = role_assignments.engineer_id)";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"alter table public.{Table} enable row level security;");
            migrationBuilder.Sql($"alter table public.{Table} force row level security;");
            migrationBuilder.Sql($@"
                create policy rls_{Table}_organization on public.{Table} for all
                    using ({Predicate}) with check ({Predicate});");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"drop policy if exists rls_{Table}_organization on public.{Table};");
            migrationBuilder.Sql($"alter table public.{Table} no force row level security;");
            migrationBuilder.Sql($"alter table public.{Table} disable row level security;");
        }
    }
}
