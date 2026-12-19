using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDirectives : Migration
    {
        private static readonly (string Table, string Predicate)[] Protected =
        [
            ("directives", "app.org_visible(organization_id)"),
            ("directive_history", "exists (select 1 from public.directives d where d.id = directive_history.directive_id)"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "directives",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    success_criteria = table.Column<string>(type: "text", nullable: true),
                    assigned_by_engineer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_to_engineer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    assigned_to_department_id = table.Column<Guid>(type: "uuid", nullable: true),
                    department_assignment_batch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    clarification_note = table.Column<string>(type: "text", nullable: true),
                    done_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    three_day_reminder_sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    due_date_reminder_sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    overdue_notified_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_directives", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "directive_history",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    directive_id = table.Column<Guid>(type: "uuid", nullable: false),
                    field = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    from_value = table.Column<string>(type: "text", nullable: true),
                    to_value = table.Column<string>(type: "text", nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ts = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_directive_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_directive_history_directives_directive_id",
                        column: x => x.directive_id,
                        principalTable: "directives",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_directive_history_directive_id",
                table: "directive_history",
                column: "directive_id");

            migrationBuilder.CreateIndex(
                name: "ix_directives_assigned_by_engineer_id",
                table: "directives",
                column: "assigned_by_engineer_id");

            migrationBuilder.CreateIndex(
                name: "ix_directives_assigned_to_department_id",
                table: "directives",
                column: "assigned_to_department_id");

            migrationBuilder.CreateIndex(
                name: "ix_directives_assigned_to_engineer_id",
                table: "directives",
                column: "assigned_to_engineer_id");

            migrationBuilder.CreateIndex(
                name: "ix_directives_department_id_status",
                table: "directives",
                columns: new[] { "assigned_to_department_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_directives_organization_id",
                table: "directives",
                column: "organization_id");

            // Organization boundary, same shape as AddRoleManagementRowLevelSecurity: directives carry
            // organization_id; history reaches its organization through its directive.
            foreach (var (table, predicate) in Protected)
            {
                migrationBuilder.Sql($"alter table public.{table} enable row level security;");
                migrationBuilder.Sql($"alter table public.{table} force row level security;");
                migrationBuilder.Sql($@"
                    create policy rls_{table}_organization on public.{table} for all
                        using ({predicate}) with check ({predicate});");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "directive_history");

            migrationBuilder.DropTable(
                name: "directives");
        }
    }
}
