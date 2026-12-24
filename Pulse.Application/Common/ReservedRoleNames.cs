namespace Pulse.Application.Common;

/// <summary>
/// Names no role may ever take, because the row-level-security layer treats them as magic strings
/// outside the role model ("service" is the unconditional bypass identity used by startup work and
/// service-to-service calls). A role named like one, then given to a person, would otherwise be a way
/// to impersonate it, so they can be neither created nor renamed into.
/// </summary>
public static class ReservedRoleNames
{
    public const string Service = "service";
    public const string SystemJob = "system_job";

    private static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Service, SystemJob };

    public static bool IsReserved(string name) => All.Contains(name);
}
