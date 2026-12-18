using Pulse.Domain.Permissions;
using Pulse.Domain.RoleManagement;
using FluentAssertions;

namespace Pulse.UnitTests.RoleManagement;

public class RoleTests
{
    private static readonly Guid OrgId = Guid.NewGuid();

    [Fact]
    public void Grant_replaces_an_existing_grant_for_the_same_permission_rather_than_adding_a_second_row()
    {
        var role = Role.Create("Test Role", OrgId);

        role.Grant("tasks.view", Scope.Team);
        role.Grant("tasks.view", Scope.Organisation);

        role.Permissions.Should().ContainSingle(p => p.PermissionKey == "tasks.view")
            .Which.Scope.Should().Be(Scope.Organisation);
    }

    [Fact]
    public void Revoke_removes_the_grant()
    {
        var role = Role.Create("Test Role", OrgId);
        role.Grant("tasks.view", Scope.Organisation);

        role.Revoke("tasks.view");

        role.Permissions.Should().BeEmpty();
    }

    [Fact]
    public void Deactivate_and_Reactivate_toggle_IsActive()
    {
        var role = Role.Create("Test Role", OrgId);
        role.IsActive.Should().BeTrue();

        role.Deactivate();
        role.IsActive.Should().BeFalse();

        role.Reactivate();
        role.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Update_trims_the_name()
    {
        var role = Role.Create("Test Role", OrgId);

        role.Update("  Renamed  ", "new description");

        role.Name.Should().Be("Renamed");
        role.Description.Should().Be("new description");
    }

    [Fact]
    public void Create_assigns_the_given_organization()
    {
        var role = Role.Create("Test Role", OrgId);

        role.OrganizationId.Should().Be(OrgId);
    }
}
