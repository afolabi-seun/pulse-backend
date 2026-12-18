using Pulse.Domain.Departments;

namespace Pulse.Application.Common.Interfaces;

public interface IDepartmentRepository
{
    Task<IReadOnlyList<Department>> ListAllAsync(CancellationToken ct = default);
    Task<Department?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<Department?> GetByNameAsync(string name, CancellationToken ct = default);
    Task AddAsync(Department department, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
