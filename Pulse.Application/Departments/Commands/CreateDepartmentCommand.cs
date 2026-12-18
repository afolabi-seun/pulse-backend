using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Teams;
using Pulse.Domain.Departments;
using Pulse.Domain.Organizations;
using MediatR;

namespace Pulse.Application.Departments.Commands;

public record CreateDepartmentCommand(
    string Name,
    Guid? HeadId,
    Guid ActorId,
    string? IpAddress) : IRequest<ServiceResult<DepartmentDto>>;

public class CreateDepartmentHandler : IRequestHandler<CreateDepartmentCommand, ServiceResult<DepartmentDto>>
{
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;
    private readonly IAuditLogRepository _audit;
    private readonly ICurrentUserService _currentUser;

    public CreateDepartmentHandler(
        IDepartmentRepository departments, IEngineerRepository engineers, IAuditLogRepository audit, ICurrentUserService currentUser)
    {
        _departments = departments;
        _engineers = engineers;
        _audit = audit;
        _currentUser = currentUser;
    }

    public async Task<ServiceResult<DepartmentDto>> Handle(CreateDepartmentCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.Name))
            return ServiceResult<DepartmentDto>.Fail("VALIDATION_ERROR", "Name is required.");

        if (await _departments.GetByNameAsync(cmd.Name, ct) is not null)
            return ServiceResult<DepartmentDto>.Fail("CONFLICT", $"A department named '{cmd.Name.Trim()}' already exists.");

        string? headName = null;
        if (cmd.HeadId is Guid headId)
        {
            // Reuses TeamHead's validation as-is: a department's head must be an active person
            // holding a department-head role, the identical rule TeamHead already enforces for a
            // team's own head - not worth a second, duplicate helper.
            if (await TeamHead.ValidateAsync(headId, _engineers, ct) is { } problem)
                return ServiceResult<DepartmentDto>.Fail(problem.Code, problem.Message);
            headName = (await _engineers.GetByIdAsync(headId, ct))!.Name;
        }

        var organizationId = _currentUser.OrganizationId ?? Organization.DefaultId;
        var department = Department.Create(cmd.Name, organizationId, cmd.HeadId);
        await _departments.AddAsync(department, ct);
        await _departments.SaveChangesAsync(ct);

        await _audit.LogAsync("DEPARTMENT_CREATED", cmd.ActorId, cmd.IpAddress,
            $"Created department {department.Id} '{department.Name}'", ct);

        return ServiceResult<DepartmentDto>.Ok(DepartmentDto.From(department, headName));
    }
}
