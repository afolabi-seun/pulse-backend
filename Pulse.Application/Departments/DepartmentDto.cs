using Pulse.Domain.Departments;

namespace Pulse.Application.Departments;

public record DepartmentDto(Guid Id, string Name, Guid? HeadId, string? HeadName, bool IsActive)
{
    public static DepartmentDto From(Department d, string? headName = null) =>
        new(d.Id, d.Name, d.HeadId, headName, d.IsActive);
}
