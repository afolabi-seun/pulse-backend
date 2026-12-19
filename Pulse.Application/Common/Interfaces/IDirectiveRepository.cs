using Pulse.Domain.Directives;

namespace Pulse.Application.Common.Interfaces;

public interface IDirectiveRepository
{
    Task<Directive?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Directive>> ListAllAsync(CancellationToken ct = default);
    /// <summary>Non-terminal (not Done, not Cancelled) directives — the candidates for
    /// DirectiveReminderJob's due-date/overdue checks (NT-02/NT-03).</summary>
    Task<IReadOnlyList<Directive>> ListActiveAsync(CancellationToken ct = default);
    /// <summary>Batch title lookup for linked tasks (BD-05) — same shape as
    /// IProjectRepository.GetNamesByIdsAsync/ITeamRepository.GetNamesByIdsAsync.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetTitlesByIdsAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default);
    /// <summary>Non-terminal (not Done, not Cancelled) directives currently routed to this
    /// department — DP-01's "deactivation is blocked while a department has open directives".</summary>
    Task<IReadOnlyList<Directive>> ListOpenForDepartmentAsync(Guid departmentId, CancellationToken ct = default);
    Task AddAsync(Directive directive, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
