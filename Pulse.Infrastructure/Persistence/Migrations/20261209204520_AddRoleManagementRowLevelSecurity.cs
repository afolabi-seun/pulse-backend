using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// RBAC port: the organization boundary for the new roles/role_permissions/departments tables,
    /// same shape as AddOrganizationRowLevelSecurity's NewlyProtected tables — roles and departments
    /// carry organization_id directly; role_permissions reaches its org through roles (roles' own
    /// policy is org-only, so EXISTS means "same org"), the same pattern alert_conversations uses
    /// through alert_rules.
    /// </summary>
    public partial class AddRoleManagementRowLevelSecurity : Migration
    {
        private static readonly (string Table, string Predicate)[] NewlyProtected =
        [
            ("roles", "app.org_visible(organization_id)"),
            ("departments", "app.org_visible(organization_id)"),
            ("role_permissions", "exists (select 1 from public.roles r where r.id = role_permissions.role_id)"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, predicate) in NewlyProtected)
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
            foreach (var (table, _) in NewlyProtected)
            {
                migrationBuilder.Sql($"drop policy if exists rls_{table}_organization on public.{table};");
                migrationBuilder.Sql($"alter table public.{table} no force row level security;");
                migrationBuilder.Sql($"alter table public.{table} disable row level security;");
            }
        }
    }
}
