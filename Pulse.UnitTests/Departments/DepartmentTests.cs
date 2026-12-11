using Pulse.Domain.Departments;
using FluentAssertions;

namespace Pulse.UnitTests.Departments;

public class DepartmentTests
{
    private static readonly Guid OrgId = Guid.NewGuid();

    [Fact]
    public void Create_assigns_the_given_organization_and_trims_the_name()
    {
        var department = Department.Create("  R&D  ", OrgId);

        department.Name.Should().Be("R&D");
        department.OrganizationId.Should().Be(OrgId);
        department.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Update_trims_the_name()
    {
        var department = Department.Create("R&D", OrgId);

        department.Update("  Research  ");

        department.Name.Should().Be("Research");
    }

    [Fact]
    public void SetHead_can_set_and_clear_the_head()
    {
        var department = Department.Create("R&D", OrgId);
        var headId = Guid.NewGuid();

        department.SetHead(headId);
        department.HeadId.Should().Be(headId);

        department.SetHead(null);
        department.HeadId.Should().BeNull();
    }

    [Fact]
    public void Deactivate_and_Reactivate_toggle_IsActive()
    {
        var department = Department.Create("R&D", OrgId);

        department.Deactivate();
        department.IsActive.Should().BeFalse();

        department.Reactivate();
        department.IsActive.Should().BeTrue();
    }
}
