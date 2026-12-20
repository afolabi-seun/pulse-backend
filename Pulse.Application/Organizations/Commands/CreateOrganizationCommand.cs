using Pulse.Application.Auth;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Users;
using Pulse.Domain.Engineers;
using Pulse.Domain.Organizations;
using Pulse.Domain.RoleManagement;
using Pulse.Domain.Teams;
using MediatR;

namespace Pulse.Application.Organizations.Commands;

public record CreateOrganizationCommand(
    string Name, string Slug, string AdminName, string AdminEmail, string? BillingEmail, string? IpAddress)
    : IRequest<ServiceResult<CreatedOrganizationDto>>;

/// <summary>
/// Creates an organization and invites its first Head (multi-tenancy Phase 2a). Operator-only — reached
/// through OperatorController, never by an org's own users. The Head gets the same activation-link invite
/// as any created user, is placed in a starter team, and from there invites everyone else in their org through the normal users flow:
/// rows they create land in their org automatically (PulseDbContext stamps the caller's org).
///
/// Runs with no caller organization, so lookups here see every org: the slug and email checks are global,
/// which is what both need to be.
/// </summary>
public class CreateOrganizationHandler : IRequestHandler<CreateOrganizationCommand, ServiceResult<CreatedOrganizationDto>>
{
    private const int DefaultBaselinePoints = 20;
    private const int DefaultBaselineCycleDays = 14;
    private const string StarterTeamName = "Engineering";

    private readonly IOrganizationRepository _organizations;
    private readonly IEngineerRepository _engineers;
    private readonly ITeamRepository _teams;
    private readonly IRoleRepository _roles;
    private readonly IRoleAssignmentSync _roleAssignments;
    private readonly IPasswordHasher _hasher;
    private readonly IJwtService _jwt;
    private readonly IAppSettings _settings;
    private readonly IEmailQueue _emailQueue;
    private readonly IAuditLogRepository _audit;

    public CreateOrganizationHandler(IOrganizationRepository organizations, IEngineerRepository engineers, IRoleRepository roles,
        IRoleAssignmentSync roleAssignments, IPasswordHasher hasher, IJwtService jwt, IAppSettings settings,
        IEmailQueue emailQueue, IAuditLogRepository audit, ITeamRepository teams)
    {
        _teams = teams;
        _organizations = organizations;
        _engineers = engineers;
        _roles = roles;
        _roleAssignments = roleAssignments;
        _hasher = hasher;
        _jwt = jwt;
        _settings = settings;
        _emailQueue = emailQueue;
        _audit = audit;
    }

    public async Task<ServiceResult<CreatedOrganizationDto>> Handle(CreateOrganizationCommand cmd, CancellationToken ct)
    {
        var slug = cmd.Slug.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return ServiceResult<CreatedOrganizationDto>.Fail("VALIDATION_ERROR", "Organization name is required.");
        if (!Organization.IsValidSlug(slug))
            return ServiceResult<CreatedOrganizationDto>.Fail("VALIDATION_ERROR",
                "Slug must be 2–50 lowercase letters, digits or hyphens, not starting or ending with a hyphen.");
        if (string.IsNullOrWhiteSpace(cmd.AdminName) || string.IsNullOrWhiteSpace(cmd.AdminEmail))
            return ServiceResult<CreatedOrganizationDto>.Fail("VALIDATION_ERROR", "The first admin's name and email are required.");

        if (await _organizations.SlugExistsAsync(slug, ct))
            return ServiceResult<CreatedOrganizationDto>.Fail("CONFLICT", $"An organization with slug '{slug}' already exists.");
        var adminEmail = cmd.AdminEmail.Trim();
        if (await _engineers.GetByEmailAsync(adminEmail, ct) is not null)
            return ServiceResult<CreatedOrganizationDto>.Fail("CONFLICT", $"An account with email '{adminEmail}' already exists.");

        var organization = Organization.Create(cmd.Name, slug, cmd.BillingEmail);
        await _organizations.AddAsync(organization, ct);

        var admin = Engineer.Create(cmd.AdminName.Trim(), adminEmail, ActivationInvite.UnusablePasswordHash(_hasher),
            Roles.HeadOfRnD, DefaultBaselinePoints, DefaultBaselineCycleDays, organization.Id);

        // A department head can only manage people inside their own department, so the first Head starts in a
        // team. Without one they could not invite anybody.
        var team = Team.Create(StarterTeamName, department: StarterTeamName, organizationId: organization.Id);
        team.SetHead(admin.Id);
        admin.SetTeam(team.Name);
        admin.AssignToTeam(team.Id);
        await _teams.AddAsync(team, ct);

        var rawToken = ActivationInvite.IssueToken(admin, _jwt, _settings);
        await _engineers.AddAsync(admin, ct);

        // This org's own independently editable copy of the starter roles (RoleCatalogSeed) — not a
        // shared global table, so one org customizing a role's grants never affects any other org.
        foreach (var roleSeed in RoleCatalogSeed.Roles)
        {
            var role = Role.Create(roleSeed.Name, organization.Id, roleSeed.Description,
                roleSeed.IsStarterRole, roleSeed.AssignableByDepartmentHeads);
            foreach (var grant in roleSeed.Grants)
                role.Grant(grant.PermissionKey, grant.Scope);
            await _roles.AddAsync(role, ct);
        }

        try
        {
            // One SaveChanges for all of it: an organization is never left without its first Head or
            // its starter roles.
            await _engineers.SaveChangesAsync(ct);
        }
        catch (DuplicateEmailException)
        {
            return ServiceResult<CreatedOrganizationDto>.Fail("CONFLICT", $"An account with email '{adminEmail}' already exists.");
        }
        await _roleAssignments.EnsureAssignedAsync(admin.Id, organization.Id, admin.Role, assignedById: null, endDate: null, ct);

        ActivationInvite.Send(_emailQueue, _settings, admin.Name, admin.Email, rawToken, organization.Name);
        await _audit.LogAsync("ORGANIZATION_CREATED", admin.Id, cmd.IpAddress,
            $"Operator created organization {organization.Id} ({slug}) with first Head {admin.Id} ({admin.Email})", ct);

        return ServiceResult<CreatedOrganizationDto>.Ok(
            new CreatedOrganizationDto(OrganizationDto.From(organization, engineerCount: 1), admin.Id, admin.Email));
    }
}
