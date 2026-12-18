using Pulse.Domain.Departments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pulse.Infrastructure.Persistence.Configurations;

public class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("departments");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id");
        builder.Property(d => d.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(d => d.HeadId).HasColumnName("head_id");
        builder.Property(d => d.IsActive).HasColumnName("is_active").IsRequired();
        OrganizationConfiguration.ConfigureOrganizationId(builder, "departments", index: false);
        builder.Property(d => d.CreatedAt).HasColumnName("created_at").IsRequired();

        // Unique per organization, not app-wide — two orgs can each have their own "Engineering" department.
        builder.HasIndex(d => new { d.OrganizationId, d.Name }).IsUnique().HasDatabaseName("ux_departments_organization_id_name");
    }
}
