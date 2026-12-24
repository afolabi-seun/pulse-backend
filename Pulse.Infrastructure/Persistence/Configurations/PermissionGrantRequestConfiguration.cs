using Pulse.Domain.RoleManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pulse.Infrastructure.Persistence.Configurations;

public class PermissionGrantRequestConfiguration : IEntityTypeConfiguration<PermissionGrantRequest>
{
    public void Configure(EntityTypeBuilder<PermissionGrantRequest> builder)
    {
        builder.ToTable("permission_grant_requests");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.RoleId).HasColumnName("role_id").IsRequired();
        builder.Property(r => r.PermissionKey).HasColumnName("permission_key").HasMaxLength(100).IsRequired();
        builder.Property(r => r.Scope).HasColumnName("scope").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.RequestedById).HasColumnName("requested_by_id").IsRequired();
        builder.Property(r => r.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.Property(r => r.DecidedById).HasColumnName("decided_by_id");
        builder.Property(r => r.DecidedAt).HasColumnName("decided_at");
        builder.Property(r => r.RejectionReason).HasColumnName("rejection_reason");
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();

        // One open request per role and permission; a decided row never blocks a fresh one.
        builder.HasIndex(r => new { r.RoleId, r.PermissionKey })
            .IsUnique()
            .HasFilter("status = 'Pending'")
            .HasDatabaseName("ux_permission_grant_requests_pending_role_permission");

        builder.HasIndex(r => r.ExpiresAt)
            .HasFilter("status = 'Pending'")
            .HasDatabaseName("ix_permission_grant_requests_pending_expires_at");
    }
}
