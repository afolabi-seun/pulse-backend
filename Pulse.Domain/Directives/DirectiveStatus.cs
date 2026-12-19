namespace Pulse.Domain.Directives;

/// <summary>Directives v2 spec, section 5.2. Assigned is the only entry point; every other status
/// is reached only through a <see cref="Directive"/> domain method's own transition check.</summary>
public enum DirectiveStatus
{
    Assigned,
    Accepted,
    NeedsClarification,
    InProgress,
    Done,
    Cancelled,
}
