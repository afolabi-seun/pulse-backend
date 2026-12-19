using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRoleAssignmentRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "role_assignment_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_engineer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_role_assignment_requests", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_role_assignment_requests_pending_engineer_role",
                table: "role_assignment_requests",
                columns: new[] { "target_engineer_id", "role_name" },
                unique: true,
                filter: "status = 'Pending'");

            // Organization boundary, "through an engineer" like role_assignments.
            migrationBuilder.Sql("alter table public.role_assignment_requests enable row level security;");
            migrationBuilder.Sql("alter table public.role_assignment_requests force row level security;");
            migrationBuilder.Sql(@"
                create policy rls_role_assignment_requests_organization on public.role_assignment_requests for all
                    using (exists (select 1 from public.engineers e where e.id = role_assignment_requests.target_engineer_id))
                    with check (exists (select 1 from public.engineers e where e.id = role_assignment_requests.target_engineer_id));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "role_assignment_requests");
        }
    }
}
