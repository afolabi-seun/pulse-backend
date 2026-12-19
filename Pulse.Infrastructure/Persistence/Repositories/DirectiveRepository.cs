using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Directives;
using Microsoft.EntityFrameworkCore;

namespace Pulse.Infrastructure.Persistence.Repositories;

public class DirectiveRepository : IDirectiveRepository
{
    private readonly PulseDbContext _db;

    public DirectiveRepository(PulseDbContext db) => _db = db;

    public async Task<Directive?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await _db.Directives.Include(d => d.History).FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task<IReadOnlyList<Directive>> ListAllAsync(CancellationToken ct = default) =>
        await _db.Directives.OrderByDescending(d => d.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, string>> GetTitlesByIdsAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default) =>
        await _db.Directives.Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Title, ct);

    public async Task<IReadOnlyList<Directive>> ListActiveAsync(CancellationToken ct = default) =>
        await _db.Directives.Where(d => d.Status != DirectiveStatus.Done && d.Status != DirectiveStatus.Cancelled).ToListAsync(ct);

    public async Task<IReadOnlyList<Directive>> ListOpenForDepartmentAsync(Guid departmentId, CancellationToken ct = default) =>
        await _db.Directives
            .Where(d => d.AssignedToDepartmentId == departmentId
                && d.Status != DirectiveStatus.Done && d.Status != DirectiveStatus.Cancelled)
            .ToListAsync(ct);

    public async Task AddAsync(Directive directive, CancellationToken ct = default) =>
        await _db.Directives.AddAsync(directive, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
