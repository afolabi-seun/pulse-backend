using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pulse.Infrastructure.Persistence.Configurations;

public class RoleAssignmentRequestConfiguration : IEntityTypeConfiguration<RoleAssignmentRequest>
{
    public void Configure(EntityTypeBuilder<RoleAssignmentRequest> builder)
    {
        builder.ToTable("role_assignment_requests");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.TargetEngineerId).HasColumnName("target_engineer_id").IsRequired();
        builder.Property(r => r.RoleName).HasColumnName("role_name").HasMaxLength(100).IsRequired();
        builder.Property(r => r.EndDate).HasColumnName("end_date");
        builder.Property(r => r.RequestedById).HasColumnName("requested_by_id").IsRequired();
        builder.Property(r => r.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.Property(r => r.DecidedById).HasColumnName("decided_by_id");
        builder.Property(r => r.DecidedAt).HasColumnName("decided_at");
        builder.Property(r => r.RejectionReason).HasColumnName("rejection_reason");
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(r => new { r.TargetEngineerId, r.RoleName })
            .IsUnique()
            .HasFilter("status = 'Pending'")
            .HasDatabaseName("ux_role_assignment_requests_pending_engineer_role");
    }
}
