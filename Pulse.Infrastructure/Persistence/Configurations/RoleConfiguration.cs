using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pulse.Infrastructure.Persistence.Configurations;

public class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("roles");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(r => r.Description).HasColumnName("description");
        builder.Property(r => r.IsStarterRole).HasColumnName("is_starter_role").IsRequired();
        builder.Property(r => r.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(r => r.AssignableByDepartmentHeads).HasColumnName("assignable_by_department_heads").IsRequired();
        OrganizationConfiguration.ConfigureOrganizationId(builder, "roles", index: false);
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();

        // Unique per organization, not app-wide — two orgs can each have their own "team_lead" role.
        builder.HasIndex(r => new { r.OrganizationId, r.Name }).IsUnique().HasDatabaseName("ux_roles_organization_id_name");

        builder.HasMany(r => r.Permissions).WithOne().HasForeignKey("RoleId").OnDelete(DeleteBehavior.Cascade);
    }
}

public class RolePermissionGrantConfiguration : IEntityTypeConfiguration<RolePermissionGrant>
{
    public void Configure(EntityTypeBuilder<RolePermissionGrant> builder)
    {
        builder.ToTable("role_permissions");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(p => p.RoleId).HasColumnName("role_id");
        builder.Property(p => p.PermissionKey).HasColumnName("permission_key").HasMaxLength(100).IsRequired();
        builder.Property(p => p.Scope).HasColumnName("scope").HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(p => new { p.RoleId, p.PermissionKey }).IsUnique().HasDatabaseName("ux_role_permissions_role_id_permission_key");
    }
}
