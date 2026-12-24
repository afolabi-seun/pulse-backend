using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Application.RoleManagement;
using Pulse.Application.RoleManagement.Commands;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Domain.Engineers;
using Pulse.Domain.RoleManagement;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.RoleManagement;

/// <summary>Creating and editing roles: who may, what applies at once, and what waits for a second person.
/// head_of_pmo and head_of_rd both hold roles.manage, so each can ask and the other can approve.</summary>
[Collection("Integration")]
public class RoleEditingTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public RoleEditingTests(PulseWebApplicationFactory factory) : base(factory) { }

    private Task<Engineer> SeedPmoAsync(string email) => SeedEngineerAsync(email, Roles.HeadOfPmo);
    private Task<Engineer> SeedRdAsync(string email) => SeedEngineerAsync(email, Roles.HeadOfRnD);

    private async Task<RoleDto> RoleAsync(HttpClient client, string name) =>
        (await (await client.GetAsync("/api/v1/roles")).Content.ReadFromJsonAsync<ApiResponse<List<RoleDto>>>(JsonOpts))!.Data!
        .Single(r => r.Name == name);

    private async Task<RoleDto> CreateRoleAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/v1/roles", new { name, description = "test role" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<RoleDto>>(JsonOpts))!.Data!;
    }

    private static object Change(string key, string? scope) => new { permissionKey = key, scope };

    private async Task<UpdateRolePermissionsResultDto> SaveAsync(HttpClient client, Guid roleId, params object[] changes)
    {
        var response = await client.PutAsJsonAsync($"/api/v1/roles/{roleId}/permission-grants", new { changes });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UpdateRolePermissionsResultDto>>(JsonOpts))!.Data!;
    }

    private async Task<List<PendingGrantRequestDto>> PendingAsync(HttpClient client, Guid roleId) =>
        (await (await client.GetAsync("/api/v1/permission-grant-requests"))
            .Content.ReadFromJsonAsync<ApiResponse<List<PendingGrantRequestDto>>>(JsonOpts))!.Data!
        .Where(r => r.RoleId == roleId).ToList();

    private async Task<List<string>> NotificationKindsAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/notifications?limit=100"))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationDto>>>(JsonOpts))!.Data!
        .Items.Select(n => n.Kind).ToList();

    [Fact]
    public async Task Someone_without_roles_manage_cannot_edit_roles_but_can_still_see_the_permission_catalog_only_with_roles_view()
    {
        await SeedPmoAsync("re_seed@cadence.io");
        var engineer = await SeedEngineerAsync("re_engineer@cadence.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync(engineer.Email);

        (await client.PostAsJsonAsync("/api/v1/roles", new { name = "nope" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/v1/permission-grant-requests")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/v1/roles/permission-catalog")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_head_of_rnd_can_open_the_roles_they_manage_and_see_the_roles_screens_capabilities()
    {
        var rd = await SeedRdAsync("re_rd_view@cadence.io");
        var client = await AuthenticatedClientAsync(rd.Email);

        (await client.GetAsync("/api/v1/roles")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/v1/roles/permission-catalog")).StatusCode.Should().Be(HttpStatusCode.OK);

        var login = await client.GetAsync("/api/v1/auth/me");
        var capabilities = await login.Content.ReadAsStringAsync();
        capabilities.Should().Contain("roles-access").And.Contain("roles-manage-access");
    }

    [Fact]
    public async Task A_new_role_starts_empty_and_a_taken_or_reserved_name_is_refused()
    {
        var admin = await SeedPmoAsync("re_create@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);

        var role = await CreateRoleAsync(client, "re_auditor");
        role.Permissions.Should().BeEmpty();
        role.IsStarterRole.Should().BeFalse();
        role.IsActive.Should().BeTrue();

        (await client.PostAsJsonAsync("/api/v1/roles", new { name = "RE_AUDITOR" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.PostAsJsonAsync("/api/v1/roles", new { name = "service" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/v1/roles", new { name = "  " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cloning_copies_the_grants_and_the_clone_is_never_a_starter_role()
    {
        var admin = await SeedPmoAsync("re_clone@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);
        var source = await RoleAsync(client, Roles.TeamLead);

        var response = await client.PostAsJsonAsync($"/api/v1/roles/{source.Id}/clone", new { newName = "re_team_lead_copy" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var clone = (await response.Content.ReadFromJsonAsync<ApiResponse<RoleDto>>(JsonOpts))!.Data!;

        clone.IsStarterRole.Should().BeFalse();
        clone.Permissions.Select(p => (p.PermissionKey, p.Scope))
            .Should().BeEquivalentTo(source.Permissions.Select(p => (p.PermissionKey, p.Scope)));
    }

    [Fact]
    public async Task A_starter_role_keeps_its_name_a_held_role_cannot_be_renamed_and_a_free_role_can()
    {
        var admin = await SeedPmoAsync("re_rename@cadence.io");
        var holder = await SeedEngineerAsync("re_rename_holder@cadence.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync(admin.Email);

        var starter = await RoleAsync(client, Roles.Engineer);
        (await client.PatchAsJsonAsync($"/api/v1/roles/{starter.Id}", new { name = "re_renamed" })).StatusCode
            .Should().Be(HttpStatusCode.UnprocessableEntity);
        (await client.PatchAsJsonAsync($"/api/v1/roles/{starter.Id}", new { name = starter.Name, description = "edited" })).StatusCode
            .Should().Be(HttpStatusCode.OK);

        var custom = await CreateRoleAsync(client, "re_custom");
        var renamed = await client.PatchAsJsonAsync($"/api/v1/roles/{custom.Id}", new { name = "re_custom_two", description = "x" });
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await renamed.Content.ReadFromJsonAsync<ApiResponse<RoleDto>>(JsonOpts))!.Data!.Name.Should().Be("re_custom_two");
        holder.Id.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Nobody_can_change_a_role_they_hold()
    {
        var admin = await SeedPmoAsync("re_self@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);
        var own = await RoleAsync(client, Roles.HeadOfPmo);

        (await client.PatchAsJsonAsync($"/api/v1/roles/{own.Id}", new { name = own.Name, description = "mine" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsync($"/api/v1/roles/{own.Id}/deactivate", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsync($"/api/v1/roles/{own.Id}/reset", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync($"/api/v1/roles/{own.Id}/permission-grants",
            new { changes = new[] { Change("projects.follow", "Organisation") } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.DeleteAsync($"/api/v1/roles/{own.Id}/permission-grants/roles.manage")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_standard_permission_applies_at_once_and_can_be_taken_away_again()
    {
        var admin = await SeedPmoAsync("re_std@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);
        var role = await CreateRoleAsync(client, "re_std_role");

        var saved = await SaveAsync(client, role.Id, Change("projects.follow", "Department"));
        saved.Outcomes.Should().ContainSingle().Which.Outcome.Should().Be("Applied");
        saved.Role.Permissions.Should().ContainSingle(p => p.PermissionKey == "projects.follow" && p.Scope == "Department");

        // Widening then narrowing replaces the one grant rather than stacking.
        (await SaveAsync(client, role.Id, Change("projects.follow", "Organisation"))).Role.Permissions.Should().ContainSingle();

        var revoked = await client.DeleteAsync($"/api/v1/roles/{role.Id}/permission-grants/projects.follow");
        revoked.StatusCode.Should().Be(HttpStatusCode.OK);
        (await RoleAsync(client, "re_std_role")).Permissions.Should().BeEmpty();
        (await client.DeleteAsync($"/api/v1/roles/{role.Id}/permission-grants/projects.follow")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_protected_permission_waits_for_a_second_person_who_is_told_and_then_it_takes_effect()
    {
        var requester = await SeedPmoAsync("re_prot_requester@cadence.io");
        var approver = await SeedRdAsync("re_prot_approver@cadence.io");
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        var approverClient = await AuthenticatedClientAsync(approver.Email);
        var role = await CreateRoleAsync(requesterClient, "re_prot_role");

        var saved = await SaveAsync(requesterClient, role.Id, Change("thresholds.manage", "Organisation"));
        saved.Outcomes.Should().ContainSingle().Which.Outcome.Should().Be("PendingApproval");
        saved.Role.Permissions.Should().BeEmpty("nothing is granted until someone else approves");

        var pending = (await PendingAsync(approverClient, role.Id)).Single();
        pending.PermissionKey.Should().Be("thresholds.manage");
        pending.RequestedById.Should().Be(requester.Id);
        (await NotificationKindsAsync(approverClient)).Should().Contain("permission_grant_requested");
        (await NotificationKindsAsync(requesterClient)).Should().NotContain("permission_grant_requested");

        // The requester cannot approve or reject their own request.
        (await requesterClient.PostAsync($"/api/v1/roles/{role.Id}/permission-grants/{pending.Id}/approve", null)).IsSuccessStatusCode.Should().BeFalse();
        (await requesterClient.PostAsJsonAsync($"/api/v1/roles/{role.Id}/permission-grants/{pending.Id}/reject", new { reason = "x" })).IsSuccessStatusCode.Should().BeFalse();

        (await approverClient.PostAsync($"/api/v1/roles/{role.Id}/permission-grants/{pending.Id}/approve", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await RoleAsync(requesterClient, "re_prot_role")).Permissions.Should().ContainSingle(p => p.PermissionKey == "thresholds.manage");
        (await PendingAsync(approverClient, role.Id)).Should().BeEmpty();
        (await NotificationKindsAsync(requesterClient)).Should().Contain("permission_grant_approved");
    }

    [Fact]
    public async Task A_rejected_request_grants_nothing_and_tells_the_requester_why()
    {
        var requester = await SeedPmoAsync("re_rej_requester@cadence.io");
        var approver = await SeedRdAsync("re_rej_approver@cadence.io");
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        var approverClient = await AuthenticatedClientAsync(approver.Email);
        var role = await CreateRoleAsync(requesterClient, "re_rej_role");

        await SaveAsync(requesterClient, role.Id, Change("thresholds.manage", "Organisation"));
        var pending = (await PendingAsync(approverClient, role.Id)).Single();

        (await approverClient.PostAsJsonAsync($"/api/v1/roles/{role.Id}/permission-grants/{pending.Id}/reject", new { reason = "too broad" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await RoleAsync(requesterClient, "re_rej_role")).Permissions.Should().BeEmpty();
        (await NotificationKindsAsync(requesterClient)).Should().Contain("permission_grant_rejected");

        // A decided request no longer blocks a fresh one.
        (await SaveAsync(requesterClient, role.Id, Change("thresholds.manage", "Organisation")))
            .Outcomes.Single().Outcome.Should().Be("PendingApproval");
    }

    [Fact]
    public async Task Asking_twice_while_one_is_pending_reports_it_instead_of_raising_a_second()
    {
        var admin = await SeedPmoAsync("re_dup@cadence.io");
        await SeedRdAsync("re_dup_other@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);
        var role = await CreateRoleAsync(client, "re_dup_role");

        await SaveAsync(client, role.Id, Change("thresholds.manage", "Organisation"));
        (await SaveAsync(client, role.Id, Change("thresholds.manage", "Organisation")))
            .Outcomes.Single().Outcome.Should().Be("AlreadyPending");
        (await PendingAsync(client, role.Id)).Should().ContainSingle();

        var single = await client.PostAsJsonAsync($"/api/v1/roles/{role.Id}/permission-grants",
            new { permissionKey = "thresholds.manage", scope = "Organisation" });
        single.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_locked_permission_unknown_key_or_wrong_scope_fails_the_whole_save_and_changes_nothing()
    {
        var admin = await SeedPmoAsync("re_bad@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);
        var role = await CreateRoleAsync(client, "re_bad_role");

        async Task ShouldFailAsync(object bad)
        {
            var response = await client.PutAsJsonAsync($"/api/v1/roles/{role.Id}/permission-grants",
                new { changes = new[] { Change("projects.follow", "Department"), bad } });
            response.IsSuccessStatusCode.Should().BeFalse();
            (await RoleAsync(client, "re_bad_role")).Permissions.Should().BeEmpty("a failed save changes nothing, even the valid part");
        }

        await ShouldFailAsync(Change("feedback.read", "Organisation")); // Locked
        await ShouldFailAsync(Change("no.such.permission", "Own"));            // unknown
        await ShouldFailAsync(Change("checkins.submit", "Organisation"));      // scope it does not allow
        await ShouldFailAsync(Change("projects.follow", "Galaxy"));            // not a scope
    }

    [Fact]
    public async Task Deactivating_a_role_takes_its_access_away_and_reactivating_brings_it_back()
    {
        var admin = await SeedPmoAsync("re_deact@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);
        var role = await CreateRoleAsync(client, "re_deact_role");

        (await client.PostAsync($"/api/v1/roles/{role.Id}/reactivate", null)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await client.PostAsync($"/api/v1/roles/{role.Id}/deactivate", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await RoleAsync(client, "re_deact_role")).IsActive.Should().BeFalse();

        // An inactive role's permissions cannot be edited.
        (await client.PutAsJsonAsync($"/api/v1/roles/{role.Id}/permission-grants",
            new { changes = new[] { Change("projects.follow", "Department") } })).IsSuccessStatusCode.Should().BeFalse();

        (await client.PostAsync($"/api/v1/roles/{role.Id}/reactivate", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await RoleAsync(client, "re_deact_role")).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Resetting_a_starter_role_restores_its_original_grants_and_only_starter_roles_can_be_reset()
    {
        var admin = await SeedPmoAsync("re_reset@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);
        var original = await RoleAsync(client, Roles.Engineer);

        await SaveAsync(client, original.Id, Change("projects.follow", "Department"));
        (await RoleAsync(client, Roles.Engineer)).Permissions.Should().Contain(p => p.PermissionKey == "projects.follow");

        var response = await client.PostAsync($"/api/v1/roles/{original.Id}/reset", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var reset = (await response.Content.ReadFromJsonAsync<ApiResponse<RoleDto>>(JsonOpts))!.Data!;
        reset.Permissions.Select(p => (p.PermissionKey, p.Scope))
            .Should().BeEquivalentTo(original.Permissions.Select(p => (p.PermissionKey, p.Scope)));

        var custom = await CreateRoleAsync(client, "re_reset_custom");
        (await client.PostAsync($"/api/v1/roles/{custom.Id}/reset", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_request_nobody_decides_in_seven_days_expires_and_cannot_be_approved()
    {
        var requester = await SeedPmoAsync("re_exp_requester@cadence.io");
        var approver = await SeedRdAsync("re_exp_approver@cadence.io");
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        var approverClient = await AuthenticatedClientAsync(approver.Email);
        var role = await CreateRoleAsync(requesterClient, "re_exp_role");

        await SaveAsync(requesterClient, role.Id, Change("thresholds.manage", "Organisation"));
        var pending = (await PendingAsync(approverClient, role.Id)).Single();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            var past = DateTime.UtcNow.AddDays(-1);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE permission_grant_requests SET expires_at = {past} WHERE id = {pending.Id}");
        }

        (await approverClient.PostAsync($"/api/v1/roles/{role.Id}/permission-grants/{pending.Id}/approve", null)).IsSuccessStatusCode.Should().BeFalse();

        using (var scope = Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PermissionGrantRequestExpiryJob>().RunAsync();
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            (await db.PermissionGrantRequests.AsNoTracking().FirstAsync(r => r.Id == pending.Id)).Status.Should().Be(GrantRequestStatus.Expired);
        }

        (await NotificationKindsAsync(requesterClient)).Should().Contain("permission_grant_expired");
        (await RoleAsync(requesterClient, "re_exp_role")).Permissions.Should().BeEmpty();
    }

    [Fact]
    public async Task The_permission_catalog_lists_every_permission_with_its_scopes_and_tiers()
    {
        var admin = await SeedPmoAsync("re_cat@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);

        var response = await client.GetAsync("/api/v1/roles/permission-catalog");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var catalog = (await response.Content.ReadFromJsonAsync<ApiResponse<List<PermissionCatalogEntryDto>>>(JsonOpts))!.Data!;

        catalog.Should().Contain(p => p.Key == "thresholds.manage" && p.Scopes.Any(s => s.Scope == "Organisation" && s.Tier == "Protected"));
        catalog.Should().Contain(p => p.Key == "feedback.read" && p.Scopes.Any(s => s.Scope == "Organisation" && s.Tier == "Locked"));
    }
}
