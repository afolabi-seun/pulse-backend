using System.Net;
using System.Net.Http.Json;
using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Application.RoleManagement;
using Pulse.Application.RoleManagement.Queries;
using Pulse.Application.Users;
using Pulse.Domain.Engineers;
using Pulse.Domain.RoleManagement;
using Pulse.Infrastructure.Persistence;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.RoleManagement;

/// <summary>A sensitive role takes effect only once a second person approves it.</summary>
[Collection("Integration")]
public class RoleAssignmentApprovalTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public RoleAssignmentApprovalTests(PulseWebApplicationFactory factory) : base(factory) { }

    // head_of_pmo holds roles.manage and roles.assign, so it can both ask and approve.
    private Task<Engineer> SeedAdminAsync(string email) => SeedEngineerAsync(email, Roles.HeadOfPmo);

    private async Task<bool> HoldsAsync(Guid engineerId, string role)
    {
        using var scope = Factory.Services.CreateScope();
        var names = await scope.ServiceProvider.GetRequiredService<IRoleAccessResolver>().GetActiveRoleNamesAsync(engineerId);
        return names.Contains(role);
    }

    private async Task<UserDto> GiveAsync(HttpClient client, Guid userId, string role)
    {
        var response = await client.PostAsJsonAsync($"/api/v1/users/{userId}/roles", new { role });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UserDto>>(JsonOpts))!.Data!;
    }

    private async Task<List<PendingRoleAssignmentRequestDto>> PendingAsync(HttpClient client, Guid targetId) =>
        (await (await client.GetAsync("/api/v1/role-assignment-requests"))
            .Content.ReadFromJsonAsync<ApiResponse<List<PendingRoleAssignmentRequestDto>>>(JsonOpts))!.Data!
        .Where(r => r.TargetEngineerId == targetId).ToList();

    private async Task<List<string>> NotificationKindsAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/notifications?limit=100"))
            .Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationDto>>>(JsonOpts))!.Data!
        .Items.Select(n => n.Kind).ToList();

    [Fact]
    public async Task A_sensitive_role_waits_for_a_second_administrator_then_takes_effect()
    {
        var requester = await SeedAdminAsync("ra_requester@cadence.io");
        var approver = await SeedAdminAsync("ra_approver@cadence.io");
        var target = await SeedEngineerAsync("ra_target@cadence.io", Roles.Engineer);
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        var approverClient = await AuthenticatedClientAsync(approver.Email);

        var user = await GiveAsync(requesterClient, target.Id, Roles.HeadOfRnD);

        user.RoleAwaitingApproval.Should().Be(Roles.HeadOfRnD);
        (await HoldsAsync(target.Id, Roles.HeadOfRnD)).Should().BeFalse();
        (await NotificationKindsAsync(approverClient)).Should().Contain("role_assignment_requested");
        var request = (await PendingAsync(approverClient, target.Id)).Should().ContainSingle().Subject;

        // The requester cannot approve their own request.
        (await requesterClient.PostAsync($"/api/v1/role-assignment-requests/{request.Id}/approve", null))
            .IsSuccessStatusCode.Should().BeFalse();
        (await HoldsAsync(target.Id, Roles.HeadOfRnD)).Should().BeFalse();

        (await approverClient.PostAsync($"/api/v1/role-assignment-requests/{request.Id}/approve", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await HoldsAsync(target.Id, Roles.HeadOfRnD)).Should().BeTrue();
        (await PendingAsync(approverClient, target.Id)).Should().BeEmpty();
        (await NotificationKindsAsync(requesterClient)).Should().Contain("role_assignment_approved");
    }

    [Fact]
    public async Task A_rejected_request_changes_nothing_and_tells_the_requester()
    {
        var requester = await SeedAdminAsync("ra2_requester@cadence.io");
        var approver = await SeedAdminAsync("ra2_approver@cadence.io");
        var target = await SeedEngineerAsync("ra2_target@cadence.io", Roles.Engineer);
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        var approverClient = await AuthenticatedClientAsync(approver.Email);
        await GiveAsync(requesterClient, target.Id, Roles.HR);
        var request = (await PendingAsync(approverClient, target.Id)).Single();

        (await approverClient.PostAsJsonAsync($"/api/v1/role-assignment-requests/{request.Id}/reject", new { reason = "Not yet" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await HoldsAsync(target.Id, Roles.HR)).Should().BeFalse();
        (await NotificationKindsAsync(requesterClient)).Should().Contain("role_assignment_rejected");
    }

    [Fact]
    public async Task The_person_receiving_the_role_cannot_approve_it()
    {
        var requester = await SeedAdminAsync("ra3_requester@cadence.io");
        var target = await SeedAdminAsync("ra3_target@cadence.io");
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        await GiveAsync(requesterClient, target.Id, Roles.HR);
        var request = (await PendingAsync(requesterClient, target.Id)).Single();

        var targetClient = await AuthenticatedClientAsync(target.Email);
        (await targetClient.PostAsync($"/api/v1/role-assignment-requests/{request.Id}/approve", null))
            .IsSuccessStatusCode.Should().BeFalse();
        (await HoldsAsync(target.Id, Roles.HR)).Should().BeFalse();
    }

    [Fact]
    public async Task An_ordinary_role_is_given_at_once_and_a_sensitive_one_is_removed_at_once()
    {
        var admin = await SeedAdminAsync("ra4_admin@cadence.io");
        var target = await SeedEngineerAsync("ra4_target@cadence.io", Roles.Engineer);
        using (var scope = Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IRoleAssignmentSync>()
                .EnsureAssignedAsync(target.Id, target.OrganizationId, Roles.HR, assignedById: null);
        var client = await AuthenticatedClientAsync(admin.Email);

        var user = await GiveAsync(client, target.Id, Roles.TeamLead);
        user.RoleAwaitingApproval.Should().BeNull();
        (await HoldsAsync(target.Id, Roles.TeamLead)).Should().BeTrue();

        (await client.DeleteAsync($"/api/v1/users/{target.Id}/roles/{Roles.HR}")).IsSuccessStatusCode.Should().BeTrue();
        (await HoldsAsync(target.Id, Roles.HR)).Should().BeFalse();
    }

    [Fact]
    public async Task An_account_cannot_be_created_straight_into_a_sensitive_role()
    {
        var admin = await SeedAdminAsync("ra5_admin@cadence.io");
        var client = await AuthenticatedClientAsync(admin.Email);

        var team = await SeedTeamAsync("RA5 Team");

        var response = await client.PostAsJsonAsync("/api/v1/users",
            new { name = "New Admin", email = "ra5_new@cadence.io", role = Roles.HeadOfRnD, baselinePoints = 20, baselineCycleDays = 14, teamId = team.Id });

        response.IsSuccessStatusCode.Should().BeFalse();
        (await response.Content.ReadAsStringAsync()).Should().Contain("second person");
    }

    [Fact]
    public async Task An_undecided_request_expires_and_the_requester_is_told()
    {
        var requester = await SeedAdminAsync("ra6_requester@cadence.io");
        var approver = await SeedAdminAsync("ra6_approver@cadence.io");
        var target = await SeedEngineerAsync("ra6_target@cadence.io", Roles.Engineer);
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        await GiveAsync(requesterClient, target.Id, Roles.HR);
        var request = (await PendingAsync(requesterClient, target.Id)).Single();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            var expiresAt = DateTime.UtcNow.AddDays(-1);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE role_assignment_requests SET expires_at = {expiresAt} WHERE id = {request.Id}");
        }

        var approverClient = await AuthenticatedClientAsync(approver.Email);
        (await approverClient.PostAsync($"/api/v1/role-assignment-requests/{request.Id}/approve", null))
            .IsSuccessStatusCode.Should().BeFalse();

        using (var scope = Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<RoleAssignmentRequestExpiryJob>().RunAsync();
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            (await db.RoleAssignmentRequests.AsNoTracking().FirstAsync(r => r.Id == request.Id))
                .Status.Should().Be(RoleRequestStatus.Expired);
        }

        (await NotificationKindsAsync(requesterClient)).Should().Contain("role_assignment_expired");
        (await HoldsAsync(target.Id, Roles.HR)).Should().BeFalse();
    }

    [Fact]
    public async Task Only_the_requester_can_withdraw_a_request()
    {
        var requester = await SeedAdminAsync("ra_w_requester@cadence.io");
        var other = await SeedAdminAsync("ra_w_other@cadence.io");
        var target = await SeedEngineerAsync("ra_w_target@cadence.io", Roles.Engineer);
        var requesterClient = await AuthenticatedClientAsync(requester.Email);
        var otherClient = await AuthenticatedClientAsync(other.Email);
        await GiveAsync(requesterClient, target.Id, Roles.HeadOfRnD);
        var request = (await PendingAsync(otherClient, target.Id)).Single();
        var url = $"/api/v1/users/{target.Id}/role-requests/{request.Id}";

        (await otherClient.DeleteAsync(url)).IsSuccessStatusCode.Should().BeFalse();
        (await requesterClient.DeleteAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PendingAsync(otherClient, target.Id)).Should().BeEmpty();
        (await otherClient.PostAsync($"/api/v1/role-assignment-requests/{request.Id}/approve", null))
            .IsSuccessStatusCode.Should().BeFalse();
        (await HoldsAsync(target.Id, Roles.HeadOfRnD)).Should().BeFalse();
    }

    [Fact]
    public async Task Asking_again_with_a_new_end_date_replaces_the_pending_request()
    {
        var requester = await SeedAdminAsync("ra_d_requester@cadence.io");
        var target = await SeedEngineerAsync("ra_d_target@cadence.io", Roles.Engineer);
        var client = await AuthenticatedClientAsync(requester.Email);
        await GiveAsync(client, target.Id, Roles.HeadOfRnD);
        var endDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30);

        (await client.PostAsJsonAsync($"/api/v1/users/{target.Id}/roles", new { role = Roles.HeadOfRnD, endDate }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await PendingAsync(client, target.Id)).Should().ContainSingle().Which.EndDate.Should().Be(endDate);
    }

    [Fact]
    public async Task Reactivating_an_account_sends_its_sensitive_role_back_for_approval()
    {
        var actor = await SeedAdminAsync("ra_r_actor@cadence.io");
        var approver = await SeedAdminAsync("ra_r_approver@cadence.io");
        var target = await SeedAdminAsync("ra_r_target@cadence.io");
        var actorClient = await AuthenticatedClientAsync(actor.Email);
        var approverClient = await AuthenticatedClientAsync(approver.Email);
        // The target's only role is sensitive, so reactivation is refused until it has another.
        (await actorClient.PatchAsJsonAsync($"/api/v1/users/{target.Id}", new { isActive = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await actorClient.PatchAsJsonAsync($"/api/v1/users/{target.Id}", new { isActive = true }))
            .IsSuccessStatusCode.Should().BeFalse();
        await GiveAsync(actorClient, target.Id, Roles.Engineer);

        var response = await actorClient.PatchAsJsonAsync($"/api/v1/users/{target.Id}", new { isActive = true });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var user = (await response.Content.ReadFromJsonAsync<ApiResponse<UserDto>>(JsonOpts))!.Data!;
        user.IsActive.Should().BeTrue();
        user.Role.Should().Be(Roles.Engineer);
        user.RolesSentForApproval.Should().Equal(Roles.HeadOfPmo);
        (await HoldsAsync(target.Id, Roles.HeadOfPmo)).Should().BeFalse();
        (await PendingAsync(approverClient, target.Id)).Should().ContainSingle();
    }
}
