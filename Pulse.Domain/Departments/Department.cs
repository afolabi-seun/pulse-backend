using Pulse.Domain.Common;
using Pulse.Domain.Organizations;

namespace Pulse.Domain.Departments;

/// <summary>
/// RBAC port (Cadence.Domain.Departments.Department — sources/Cadence Specification Role-Based
/// Access Control.docx, section 5.5): a real record for what Team.Department has held as free text
/// until now. A team belongs to one department; a department has one head (an engineer — not
/// necessarily the holder of a specific "head of X" role). One engineer can head more than one
/// department. Unlike Cadence, a Department belongs to exactly one <see cref="Organization"/> — one
/// org's org chart must never be visible to another.
/// </summary>
public class Department : Entity
{
    public string Name { get; private set; } = string.Empty;
    public Guid? HeadId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public Guid OrganizationId { get; private set; } = Organization.DefaultId;

    private Department() { }

    public static Department Create(string name, Guid organizationId, Guid? headId = null) =>
        new() { Name = name.Trim(), OrganizationId = organizationId, HeadId = headId };

    public void Update(string name) => Name = name.Trim();

    public void SetHead(Guid? headId) => HeadId = headId;

    public void Deactivate() => IsActive = false;

    public void Reactivate() => IsActive = true;
}
