namespace Pulse.Domain.Permissions;

/// <summary>
/// RBAC port (Cadence.Domain.Permissions.Scope — sources/Cadence Specification Role-Based Access
/// Control.docx, section 5.3): which records a permission grant covers. Ordered narrowest to
/// widest — enum values compare by their underlying int.
/// </summary>
public enum Scope
{
    /// <summary>Records the person created or is assigned to.</summary>
    Own,
    /// <summary>Records belonging to the person's team.</summary>
    Team,
    /// <summary>Records belonging to any team in the person's department, or in a department they head.</summary>
    Department,
    /// <summary>All records in the caller's organization.</summary>
    Organisation,
}
