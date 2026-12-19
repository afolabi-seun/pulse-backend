using Pulse.Domain.Directives;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pulse.Infrastructure.Persistence.Configurations;

public class DirectiveHistoryConfiguration : IEntityTypeConfiguration<DirectiveHistory>
{
    public void Configure(EntityTypeBuilder<DirectiveHistory> builder)
    {
        builder.ToTable("directive_history");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(h => h.DirectiveId).HasColumnName("directive_id").IsRequired();
        builder.Property(h => h.Field).HasColumnName("field").HasMaxLength(50).IsRequired();
        builder.Property(h => h.OldValue).HasColumnName("from_value");
        builder.Property(h => h.NewValue).HasColumnName("to_value");
        builder.Property(h => h.ActorId).HasColumnName("actor_id").IsRequired();
        builder.Property(h => h.ChangedAt).HasColumnName("ts").IsRequired();

        builder.HasIndex(h => h.DirectiveId).HasDatabaseName("ix_directive_history_directive_id");
    }
}
