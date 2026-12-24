using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPermissionGrantRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "permission_grant_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permission_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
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
                    table.PrimaryKey("PK_permission_grant_requests", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_permission_grant_requests_pending_expires_at",
                table: "permission_grant_requests",
                column: "expires_at",
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ux_permission_grant_requests_pending_role_permission",
                table: "permission_grant_requests",
                columns: new[] { "role_id", "permission_key" },
                unique: true,
                filter: "status = 'Pending'");

            // Organization boundary, "through its role" like role_permissions: roles' own policy is org-only,
            // so EXISTS means "same organization".
            migrationBuilder.Sql("alter table public.permission_grant_requests enable row level security;");
            migrationBuilder.Sql("alter table public.permission_grant_requests force row level security;");
            migrationBuilder.Sql(@"
                create policy rls_permission_grant_requests_organization on public.permission_grant_requests for all
                    using (exists (select 1 from public.roles r where r.id = permission_grant_requests.role_id))
                    with check (exists (select 1 from public.roles r where r.id = permission_grant_requests.role_id));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "permission_grant_requests");
        }
    }
}
