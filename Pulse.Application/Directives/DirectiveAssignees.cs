using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Engineers;

namespace Pulse.Application.Directives;

/// <summary>Who a directive can be assigned to as a person: anyone who currently holds Leadership or
/// Operating Executive, whether or not it is their primary role.</summary>
public static class DirectiveAssignees
{
    public static async Task<IReadOnlyList<Engineer>> ListAsync(IEngineerRepository engineers, CancellationToken ct) =>
        (await engineers.ListByRoleAsync(Roles.Leadership, ct))
            .Concat(await engineers.ListByRoleAsync(Roles.OperatingExecutive, ct))
            .Where(e => e.IsActive)
            .DistinctBy(e => e.Id)
            .OrderBy(e => e.Name)
            .ToList();

    public static async Task<bool> IsEligibleAsync(Guid engineerId, IEngineerRepository engineers, CancellationToken ct) =>
        (await ListAsync(engineers, ct)).Any(e => e.Id == engineerId);
}
