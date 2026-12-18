using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class DepartmentRepository : IDepartmentRepository
{
    private readonly PulseDbContext _db;

    public DepartmentRepository(PulseDbContext db) => _db = db;

    public async Task<IReadOnlyList<Department>> ListAllAsync(CancellationToken ct = default) =>
        await _db.Departments.OrderBy(d => d.Name).ToListAsync(ct);

    public Task<Department?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        _db.Departments.FirstOrDefaultAsync(d => d.Id == id, ct);

    // Case-insensitive: the unique index is case-sensitive at the DB level, but a friendlier
    // VALIDATION_ERROR on a near-duplicate name is better than a raw constraint violation. The
    // ambient organization query filter already scopes this to the caller's own org.
    public Task<Department?> GetByNameAsync(string name, CancellationToken ct = default) =>
        _db.Departments.FirstOrDefaultAsync(d => d.Name.ToLower() == name.ToLower(), ct);

    public async Task AddAsync(Department department, CancellationToken ct = default) =>
        await _db.Departments.AddAsync(department, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) =>
        _db.SaveChangesAsync(ct);
}
