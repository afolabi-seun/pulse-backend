using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;
using FluentAssertions;

namespace Pulse.UnitTests.RoleManagement;

public class RoleAssignmentTests
{
    [Fact]
    public void An_assignment_with_no_end_date_is_always_active()
    {
        var assignment = RoleAssignment.Create(Guid.NewGuid(), Guid.NewGuid());

        assignment.IsActiveOn(DateOnly.FromDateTime(DateTime.UtcNow.AddYears(10))).Should().BeTrue();
    }

    [Fact]
    public void An_assignment_is_active_through_and_including_its_end_date()
    {
        var endDate = new DateOnly(2026, 12, 31);
        var assignment = RoleAssignment.Create(Guid.NewGuid(), Guid.NewGuid(), endDate);

        assignment.IsActiveOn(endDate).Should().BeTrue("the end date is the last day it grants access, inclusive");
        assignment.IsActiveOn(endDate.AddDays(1)).Should().BeFalse();
        assignment.IsActiveOn(endDate.AddDays(-1)).Should().BeTrue();
    }
}

public class RolePermissionResolverTests
{
    private static readonly Guid OrgId = Guid.NewGuid();

    [Fact]
    public void Unions_grants_across_every_active_role()
    {
        var roleA = Role.Create("A", OrgId);
        roleA.Grant("tasks.view", Scope.Team);
        var roleB = Role.Create("B", OrgId);
        roleB.Grant("wiki.edit", Scope.Department);

        var resolved = RolePermissionResolver.Resolve([roleA, roleB]);

        resolved.Should().ContainKey("tasks.view").WhoseValue.Should().Be(Scope.Team);
        resolved.Should().ContainKey("wiki.edit").WhoseValue.Should().Be(Scope.Department);
    }

    [Fact]
    public void When_two_roles_grant_the_same_permission_the_widest_scope_wins()
    {
        var narrower = Role.Create("Narrower", OrgId);
        narrower.Grant("tasks.view", Scope.Team);
        var wider = Role.Create("Wider", OrgId);
        wider.Grant("tasks.view", Scope.Organisation);

        RolePermissionResolver.Resolve([narrower, wider])["tasks.view"].Should().Be(Scope.Organisation);
        // Order must not matter — resolution is a union, not "last one wins".
        RolePermissionResolver.Resolve([wider, narrower])["tasks.view"].Should().Be(Scope.Organisation);
    }

    [Fact]
    public void An_inactive_role_contributes_no_grants()
    {
        var role = Role.Create("Deactivated", OrgId);
        role.Grant("tasks.view", Scope.Organisation);
        role.Deactivate();

        RolePermissionResolver.Resolve([role]).Should().BeEmpty();
    }

    [Fact]
    public void No_active_roles_resolves_to_no_permissions()
    {
        RolePermissionResolver.Resolve([]).Should().BeEmpty();
    }
}
