using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;

namespace Pulse.Application.Feedback;

/// <summary>RBAC port (RB-20): whose feedback a reader may see, via resolved "feedback.read"
/// permission+scope — Organisation scope (HeadOfPmo, HR; ProjectManager is seeded nowhere for this
/// key and can never actually reach either real handler, since FeedbackController gates on
/// AnyHead/HrRead, same as before the cutover) sees every department's; Department scope sees only
/// the caller's own team's Department label. Shared by the entries list and the patterns summary so
/// the two tabs of the inbox always cover the same people.</summary>
public static class FeedbackScope
{
    /// <summary>The department the caller is limited to, or null for organisation-wide.</summary>
    public static async Task<string?> ResolveDepartmentAsync(
        Guid actorId, IRoleAccessResolver resolver, IEngineerRepository engineers, ITeamRepository teams, CancellationToken ct)
    {
        var resolved = await resolver.ResolveAsync(actorId, ct);
        if (resolved.TryGetValue("feedback.read", out var scope) && scope == Scope.Organisation)
            return null;

        var caller = await engineers.GetByIdAsync(actorId, ct);
        if (caller?.TeamId is not Guid teamId)
            return null;

        var team = await teams.GetByIdAsync(teamId, ct);
        return team?.Department;
    }
}
