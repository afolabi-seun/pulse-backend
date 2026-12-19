using Pulse.Application.Common.Interfaces;
using Pulse.Application.Departments.Commands;
using Pulse.Application.Departments.Queries;
using Pulse.Domain.Departments;
using Pulse.Domain.Directives;
using Pulse.Domain.Engineers;
using FluentAssertions;
using Moq;

namespace Pulse.UnitTests.Departments;

public class DepartmentHandlerTests
{
    private static readonly Guid OrgId = Guid.NewGuid();

    private readonly Mock<IDepartmentRepository> _departments = new();
    private readonly Mock<IEngineerRepository> _engineers = new();
    private readonly Mock<IAuditLogRepository> _audit = new();
    private readonly Mock<IDirectiveRepository> _directives = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();

    public DepartmentHandlerTests()
    {
        _currentUser.Setup(c => c.OrganizationId).Returns(OrgId);
        _directives.Setup(d => d.ListOpenForDepartmentAsync(It.IsAny<Guid>(), default)).ReturnsAsync(Array.Empty<Directive>());
    }

    private static Engineer NewHead(string role) =>
        Engineer.Create("Head", "head@test.io", "hash", role, 20, 14);

    // ── CreateDepartmentHandler ───────────────────────────────────────────

    private CreateDepartmentHandler CreateCreateHandler() =>
        new(_departments.Object, _engineers.Object, _audit.Object, _currentUser.Object);

    [Fact]
    public async Task Create_rejects_a_blank_name()
    {
        var result = await CreateCreateHandler().Handle(
            new CreateDepartmentCommand("   ", null, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("VALIDATION_ERROR");
    }

    [Fact]
    public async Task Create_rejects_a_name_that_already_exists()
    {
        _departments.Setup(d => d.GetByNameAsync("R&D", default)).ReturnsAsync(Department.Create("R&D", OrgId));

        var result = await CreateCreateHandler().Handle(
            new CreateDepartmentCommand("R&D", null, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("CONFLICT");
    }

    [Fact]
    public async Task Create_rejects_a_head_who_does_not_hold_a_department_head_role()
    {
        var notAHead = NewHead(Roles.Engineer);
        _departments.Setup(d => d.GetByNameAsync("R&D", default)).ReturnsAsync((Department?)null);
        _engineers.Setup(e => e.GetByIdAsync(notAHead.Id, default)).ReturnsAsync(notAHead);

        var result = await CreateCreateHandler().Handle(
            new CreateDepartmentCommand("R&D", notAHead.Id, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("VALIDATION_ERROR");
    }

    [Fact]
    public async Task Create_succeeds_with_a_valid_head()
    {
        var head = NewHead(Roles.HeadOfRnD);
        _departments.Setup(d => d.GetByNameAsync("R&D", default)).ReturnsAsync((Department?)null);
        _engineers.Setup(e => e.GetByIdAsync(head.Id, default)).ReturnsAsync(head);

        var result = await CreateCreateHandler().Handle(
            new CreateDepartmentCommand("R&D", head.Id, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Name.Should().Be("R&D");
        result.Data.HeadId.Should().Be(head.Id);
        result.Data.HeadName.Should().Be(head.Name);
        _departments.Verify(d => d.AddAsync(It.IsAny<Department>(), default), Times.Once);
    }

    // ── UpdateDepartmentHandler ───────────────────────────────────────────

    private UpdateDepartmentHandler CreateUpdateHandler() =>
        new(_departments.Object, _engineers.Object, _directives.Object, _audit.Object);

    [Fact]
    public async Task Update_returns_NOT_FOUND_for_an_unknown_department()
    {
        _departments.Setup(d => d.GetByIdAsync(It.IsAny<Guid>(), default)).ReturnsAsync((Department?)null);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(Guid.NewGuid(), "New name", null, null, null, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Update_rejects_renaming_to_another_departments_name()
    {
        var department = Department.Create("R&D", OrgId);
        var other = Department.Create("Design", OrgId);
        _departments.Setup(d => d.GetByIdAsync(department.Id, default)).ReturnsAsync(department);
        _departments.Setup(d => d.GetByNameAsync("Design", default)).ReturnsAsync(other);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(department.Id, "Design", null, null, null, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("CONFLICT");
    }

    [Fact]
    public async Task Update_allows_renaming_a_department_to_its_own_current_name()
    {
        var department = Department.Create("R&D", OrgId);
        _departments.Setup(d => d.GetByIdAsync(department.Id, default)).ReturnsAsync(department);
        _departments.Setup(d => d.GetByNameAsync("R&D", default)).ReturnsAsync(department);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(department.Id, "R&D", null, null, null, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Update_clears_the_head_when_asked()
    {
        var head = NewHead(Roles.HeadOfRnD);
        var department = Department.Create("R&D", OrgId, head.Id);
        _departments.Setup(d => d.GetByIdAsync(department.Id, default)).ReturnsAsync(department);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(department.Id, null, null, true, null, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeTrue();
        result.Data!.HeadId.Should().BeNull();
    }

    [Fact]
    public async Task Update_sets_a_new_valid_head()
    {
        var department = Department.Create("R&D", OrgId);
        var head = NewHead(Roles.HeadOfRnD);
        _departments.Setup(d => d.GetByIdAsync(department.Id, default)).ReturnsAsync(department);
        _engineers.Setup(e => e.GetByIdAsync(head.Id, default)).ReturnsAsync(head);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(department.Id, null, head.Id, null, null, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeTrue();
        result.Data!.HeadId.Should().Be(head.Id);
    }

    [Fact]
    public async Task Update_deactivates_an_active_department()
    {
        var department = Department.Create("R&D", OrgId);
        _departments.Setup(d => d.GetByIdAsync(department.Id, default)).ReturnsAsync(department);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(department.Id, null, null, null, true, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeTrue();
        result.Data!.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Update_reactivates_an_inactive_department()
    {
        var department = Department.Create("R&D", OrgId);
        department.Deactivate();
        _departments.Setup(d => d.GetByIdAsync(department.Id, default)).ReturnsAsync(department);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(department.Id, null, null, null, false, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeTrue();
        result.Data!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Update_deactivating_an_already_inactive_department_is_a_silent_no_op()
    {
        var department = Department.Create("R&D", OrgId);
        department.Deactivate();
        _departments.Setup(d => d.GetByIdAsync(department.Id, default)).ReturnsAsync(department);

        var result = await CreateUpdateHandler().Handle(
            new UpdateDepartmentCommand(department.Id, null, null, null, true, Guid.NewGuid(), null), default);

        result.IsSuccess.Should().BeTrue();
        result.Data!.IsActive.Should().BeFalse();
        _audit.Verify(a => a.LogAsync("DEPARTMENT_DEACTIVATED", It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), default), Times.Never);
    }

    // ── ListDepartmentsHandler / GetDepartmentHandler ────────────────────

    [Fact]
    public async Task List_denormalizes_head_names()
    {
        var head = NewHead(Roles.HeadOfRnD);
        var department = Department.Create("R&D", OrgId, head.Id);
        _departments.Setup(d => d.ListAllAsync(default)).ReturnsAsync(new[] { department });
        _engineers.Setup(e => e.GetByIdsAsync(It.Is<IReadOnlyList<Guid>>(ids => ids.Contains(head.Id)), default))
            .ReturnsAsync(new[] { head });

        var result = await new ListDepartmentsHandler(_departments.Object, _engineers.Object)
            .Handle(new ListDepartmentsQuery(), default);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Single().HeadName.Should().Be(head.Name);
    }

    [Fact]
    public async Task Get_returns_NOT_FOUND_for_an_unknown_department()
    {
        _departments.Setup(d => d.GetByIdAsync(It.IsAny<Guid>(), default)).ReturnsAsync((Department?)null);

        var result = await new GetDepartmentHandler(_departments.Object, _engineers.Object)
            .Handle(new GetDepartmentQuery(Guid.NewGuid()), default);

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("NOT_FOUND");
    }
}
