using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pulse.Infrastructure.Persistence.Configurations;

public class RoleAssignmentConfiguration : IEntityTypeConfiguration<RoleAssignment>
{
    public void Configure(EntityTypeBuilder<RoleAssignment> builder)
    {
        builder.ToTable("role_assignments");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasColumnName("id");
        builder.Property(a => a.EngineerId).HasColumnName("engineer_id").IsRequired();
        builder.Property(a => a.RoleId).HasColumnName("role_id").IsRequired();
        builder.Property(a => a.EndDate).HasColumnName("end_date");
        builder.Property(a => a.AssignedById).HasColumnName("assigned_by_id");
        builder.Property(a => a.ExpiryReminderSentAt).HasColumnName("expiry_reminder_sent_at");
        builder.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(a => a.EngineerId).HasDatabaseName("ix_role_assignments_engineer_id");
        builder.HasIndex(a => a.RoleId).HasDatabaseName("ix_role_assignments_role_id");
    }
}
