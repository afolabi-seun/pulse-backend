namespace Pulse.Domain.Directives;

/// <summary>Directives v2 spec, DR-03/AC-04 — "every change, with who made it and when." Same shape
/// as Pulse.Domain.Tasks.TaskHistory: one row per field change, Field naming which one.</summary>
public class DirectiveHistory
{
    public Guid Id { get; private set; } // EF Core generates via ValueGeneratedOnAdd
    public Guid DirectiveId { get; private set; }
    public string Field { get; private set; } = string.Empty;
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTime ChangedAt { get; private set; } = DateTime.UtcNow;

    private DirectiveHistory() { }

    public static DirectiveHistory Record(Guid directiveId, string field, string? oldValue, string? newValue, Guid actorId) =>
        new() { DirectiveId = directiveId, Field = field, OldValue = oldValue, NewValue = newValue, ActorId = actorId };
}
