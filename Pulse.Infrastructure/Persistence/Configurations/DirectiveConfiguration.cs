using Pulse.Domain.Directives;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pulse.Infrastructure.Persistence.Configurations;

public class DirectiveConfiguration : IEntityTypeConfiguration<Directive>
{
    public void Configure(EntityTypeBuilder<Directive> builder)
    {
        builder.ToTable("directives");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id");
        builder.Property(d => d.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.HasIndex(d => d.OrganizationId).HasDatabaseName("ix_directives_organization_id");
        builder.Property(d => d.Title).HasColumnName("title").HasMaxLength(500).IsRequired();
        builder.Property(d => d.Description).HasColumnName("description");
        builder.Property(d => d.SuccessCriteria).HasColumnName("success_criteria");
        builder.Property(d => d.AssignedByEngineerId).HasColumnName("assigned_by_engineer_id").IsRequired();
        builder.Property(d => d.AssignedToEngineerId).HasColumnName("assigned_to_engineer_id");
        builder.Property(d => d.AssignedToDepartmentId).HasColumnName("assigned_to_department_id");
        builder.Property(d => d.DepartmentAssignmentBatchId).HasColumnName("department_assignment_batch_id");
        builder.Property(d => d.DueDate).HasColumnName("due_date").IsRequired();
        builder.Property(d => d.Priority).HasColumnName("priority")
            .HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(d => d.Status).HasColumnName("status")
            .HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(d => d.ClarificationNote).HasColumnName("clarification_note");
        builder.Property(d => d.DoneAt).HasColumnName("done_at");
        builder.Property(d => d.ThreeDayReminderSentAt).HasColumnName("three_day_reminder_sent_at");
        builder.Property(d => d.DueDateReminderSentAt).HasColumnName("due_date_reminder_sent_at");
        builder.Property(d => d.OverdueNotifiedAt).HasColumnName("overdue_notified_at");
        builder.Property(d => d.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(d => d.AssignedByEngineerId).HasDatabaseName("ix_directives_assigned_by_engineer_id");
        builder.HasIndex(d => d.AssignedToEngineerId).HasDatabaseName("ix_directives_assigned_to_engineer_id");
        builder.HasIndex(d => d.AssignedToDepartmentId).HasDatabaseName("ix_directives_assigned_to_department_id");
        builder.HasIndex(d => new { d.AssignedToDepartmentId, d.Status }).HasDatabaseName("ix_directives_department_id_status");

        builder.HasMany(d => d.History).WithOne().HasForeignKey("DirectiveId").OnDelete(DeleteBehavior.Cascade);
    }
}
