using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Common;
using Pulse.Domain.Organizations;
using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;
using MediatR;

namespace Pulse.Application.RoleManagement.Commands;

/// <summary>Creates a role with no permissions. An empty role grants nobody anything, so there is nothing
/// to approve; permissions are added afterwards, and sensitive ones go for approval then.</summary>
public record CreateRoleCommand(
    string Name, string? Description, bool AssignableByDepartmentHeads, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<RoleDto>>;

public class CreateRoleHandler : IRequestHandler<CreateRoleCommand, ServiceResult<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;
    private readonly IAuditLogRepository _audit;

    public CreateRoleHandler(IRoleRepository roles, IEngineerRepository engineers, IAuditLogRepository audit)
    {
        _roles = roles;
        _engineers = engineers;
        _audit = audit;
    }

    public async Task<ServiceResult<RoleDto>> Handle(CreateRoleCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", "Name is required.");

        var name = cmd.Name.Trim();
        if (ReservedRoleNames.IsReserved(name))
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", $"'{name}' is a reserved name and cannot be used for a role.");
        if ((await _roles.ListAllAsync(ct)).Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            return ServiceResult<RoleDto>.Fail("CONFLICT", $"A role named '{name}' already exists.");

        // The organization is stamped from the caller on save.
        var role = Role.Create(name, Organization.DefaultId, cmd.Description, isStarterRole: false, cmd.AssignableByDepartmentHeads);
        await _roles.AddAsync(role, ct);
        await _roles.SaveChangesAsync(ct);

        await _audit.LogAsync("ROLE_CREATED", cmd.ActorId, cmd.IpAddress, $"Created role '{role.Name}' ({role.Id})", ct);

        return ServiceResult<RoleDto>.Ok(await RoleDto.ForAsync(role, _engineers, ct));
    }
}

/// <summary>Copies a role's current grants onto a new role directly, without the approval step: they were
/// already sanctioned on the source, so copying them grants nothing new. A clone is never a starter role.</summary>
public record CloneRoleCommand(Guid SourceRoleId, string NewName, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<RoleDto>>;

public class CloneRoleHandler : IRequestHandler<CloneRoleCommand, ServiceResult<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;
    private readonly IAuditLogRepository _audit;

    public CloneRoleHandler(IRoleRepository roles, IEngineerRepository engineers, IAuditLogRepository audit)
    {
        _roles = roles;
        _engineers = engineers;
        _audit = audit;
    }

    public async Task<ServiceResult<RoleDto>> Handle(CloneRoleCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.NewName))
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", "Name is required.");

        var source = await _roles.GetByIdAsync(cmd.SourceRoleId, ct);
        if (source is null)
            return ServiceResult<RoleDto>.Fail("NOT_FOUND", $"Role '{cmd.SourceRoleId}' not found.");

        var name = cmd.NewName.Trim();
        if (ReservedRoleNames.IsReserved(name))
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", $"'{name}' is a reserved name and cannot be used for a role.");
        if ((await _roles.ListAllAsync(ct)).Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            return ServiceResult<RoleDto>.Fail("CONFLICT", $"A role named '{name}' already exists.");

        var clone = Role.Create(name, Organization.DefaultId, source.Description, isStarterRole: false, source.AssignableByDepartmentHeads);
        foreach (var grant in source.Permissions)
            clone.Grant(grant.PermissionKey, grant.Scope);

        await _roles.AddAsync(clone, ct);
        await _roles.SaveChangesAsync(ct);

        await _audit.LogAsync("ROLE_CLONED", cmd.ActorId, cmd.IpAddress,
            $"Cloned role '{source.Name}' ({source.Id}) as '{clone.Name}' ({clone.Id})", ct);

        return ServiceResult<RoleDto>.Ok(await RoleDto.ForAsync(clone, _engineers, ct));
    }
}

/// <summary>Renames a role or changes its description. Permissions are edited separately.</summary>
public record UpdateRoleCommand(Guid RoleId, string Name, string? Description, Guid ActorId, string? IpAddress)
    : IRequest<ServiceResult<RoleDto>>;

public class UpdateRoleHandler : IRequestHandler<UpdateRoleCommand, ServiceResult<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;

    public UpdateRoleHandler(IRoleRepository roles, IEngineerRepository engineers, IRoleAccessResolver roleAccess, IAuditLogRepository audit)
    {
        _roles = roles;
        _engineers = engineers;
        _roleAccess = roleAccess;
        _audit = audit;
    }

    public async Task<ServiceResult<RoleDto>> Handle(UpdateRoleCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", "Name is required.");

        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
            return ServiceResult<RoleDto>.Fail("NOT_FOUND", $"Role '{cmd.RoleId}' not found.");

        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<RoleDto>.Fail(selfProblem.Code, selfProblem.Message);

        var name = cmd.Name.Trim();
        if (ReservedRoleNames.IsReserved(name))
            return ServiceResult<RoleDto>.Fail("VALIDATION_ERROR", $"'{name}' is a reserved name and cannot be used for a role.");
        if ((await _roles.ListAllAsync(ct)).Any(r => r.Id != role.Id && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            return ServiceResult<RoleDto>.Fail("CONFLICT", $"A role named '{name}' already exists.");

        var renaming = !string.Equals(role.Name, name, StringComparison.Ordinal);
        // The app refers to starter roles by name (their access rules and menus are keyed on it).
        if (renaming && role.IsStarterRole)
            return ServiceResult<RoleDto>.Fail("BUSINESS_RULE_VIOLATION", "A starter role keeps its name. Change its description, or clone it under another name.");

        // A person's primary role is recorded by name, so renaming a role someone holds would leave them on a role that no longer exists.
        if (renaming && (await _engineers.ListByRoleAsync(role.Name, ct)).Count > 0)
            return ServiceResult<RoleDto>.Fail("BUSINESS_RULE_VIOLATION", "This role is held by people, so it cannot be renamed. Change its description, or clone it under the new name.");

        var oldName = role.Name;
        role.Update(name, cmd.Description);
        await _roles.SaveChangesAsync(ct);

        await _audit.LogAsync("ROLE_UPDATED", cmd.ActorId, cmd.IpAddress,
            $"Updated role '{role.Id}' (was '{oldName}', now '{role.Name}')", ct);

        return ServiceResult<RoleDto>.Ok(await RoleDto.ForAsync(role, _engineers, ct));
    }
}

/// <summary>Removes the role's access from everyone who holds it. Nothing else changes: access resolution
/// already ignores inactive roles, so their assignments stay and come back on reactivation.</summary>
public record DeactivateRoleCommand(Guid RoleId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<RoleDto>>;

public class DeactivateRoleHandler : IRequestHandler<DeactivateRoleCommand, ServiceResult<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;

    public DeactivateRoleHandler(IRoleRepository roles, IEngineerRepository engineers, IRoleAccessResolver roleAccess, IAuditLogRepository audit)
    {
        _roles = roles;
        _engineers = engineers;
        _roleAccess = roleAccess;
        _audit = audit;
    }

    public async Task<ServiceResult<RoleDto>> Handle(DeactivateRoleCommand cmd, CancellationToken ct)
    {
        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
            return ServiceResult<RoleDto>.Fail("NOT_FOUND", $"Role '{cmd.RoleId}' not found.");
        if (!role.IsActive)
            return ServiceResult<RoleDto>.Fail("BUSINESS_RULE_VIOLATION", "This role is already deactivated.");

        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<RoleDto>.Fail(selfProblem.Code, selfProblem.Message);
        if (await RolesManageMinimumHoldersGuard.CheckForRoleDeactivationAsync(_roles, _engineers, role, ct) is { } holdersProblem)
            return ServiceResult<RoleDto>.Fail(holdersProblem.Code, holdersProblem.Message);

        role.Deactivate();
        await _roles.SaveChangesAsync(ct);

        await _audit.LogAsync("ROLE_DEACTIVATED", cmd.ActorId, cmd.IpAddress, $"Deactivated role '{role.Name}' ({role.Id})", ct);

        return ServiceResult<RoleDto>.Ok(await RoleDto.ForAsync(role, _engineers, ct));
    }
}

public record ReactivateRoleCommand(Guid RoleId, Guid ActorId, string? IpAddress) : IRequest<ServiceResult<RoleDto>>;

public class ReactivateRoleHandler : IRequestHandler<ReactivateRoleCommand, ServiceResult<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IEngineerRepository _engineers;
    private readonly IRoleAccessResolver _roleAccess;
    private readonly IAuditLogRepository _audit;

    public ReactivateRoleHandler(IRoleRepository roles, IEngineerRepository engineers, IRoleAccessResolver roleAccess, IAuditLogRepository audit)
    {
        _roles = roles;
        _engineers = engineers;
        _roleAccess = roleAccess;
        _audit = audit;
    }

    public async Task<ServiceResult<RoleDto>> Handle(ReactivateRoleCommand cmd, CancellationToken ct)
    {
        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
            return ServiceResult<RoleDto>.Fail("NOT_FOUND", $"Role '{cmd.RoleId}' not found.");
        if (role.IsActive)
            return ServiceResult<RoleDto>.Fail("BUSINESS_RULE_VIOLATION", "This role is already active.");

        // A deactivated role can still be someone's cached role, so the actor may hold it.
        if (RoleSelfChangeGuard.Check(await _roleAccess.GetActiveRoleNamesAsync(cmd.ActorId, ct), role) is { } selfProblem)
            return ServiceResult<RoleDto>.Fail(selfProblem.Code, selfProblem.Message);

        role.Reactivate();
        await _roles.SaveChangesAsync(ct);

        await _audit.LogAsync("ROLE_REACTIVATED", cmd.ActorId, cmd.IpAddress, $"Reactivated role '{role.Name}' ({role.Id})", ct);

        return ServiceResult<RoleDto>.Ok(await RoleDto.ForAsync(role, _engineers, ct));
    }
}
