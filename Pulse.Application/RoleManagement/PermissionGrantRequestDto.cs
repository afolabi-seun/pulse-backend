using Pulse.Domain.RoleManagement;

namespace Pulse.Application.RoleManagement;

// Scope and Status go out as their names: the API has no string-enum JSON converter, so the enums
// themselves would serialize as raw integers.
public record PermissionGrantRequestDto(
    Guid Id,
    Guid RoleId,
    string PermissionKey,
    string Scope,
    Guid RequestedById,
    string Status,
    DateTime ExpiresAt,
    Guid? DecidedById,
    DateTime? DecidedAt,
    string? RejectionReason)
{
    public static PermissionGrantRequestDto From(PermissionGrantRequest request) => new(
        request.Id, request.RoleId, request.PermissionKey, request.Scope.ToString(), request.RequestedById,
        request.Status.ToString(), request.ExpiresAt, request.DecidedById, request.DecidedAt, request.RejectionReason);
}

/// <summary>What happened to one requested permission: applied at once, put up for approval, or already waiting.</summary>
public record PermissionGrantOutcomeDto(string Outcome, Guid RoleId, string PermissionKey, string Scope, PermissionGrantRequestDto? Request);
