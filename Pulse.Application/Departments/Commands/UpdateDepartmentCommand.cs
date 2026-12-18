using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Teams;
using MediatR;

namespace Pulse.Application.Departments.Commands;

public record UpdateDepartmentCommand(
    Guid DepartmentId,
    string? Name,
    Guid? HeadId,
    bool? ClearHead,
    bool? Deactivate,
    Guid ActorId,
    string? IpAddress) : IRequest<ServiceResult<DepartmentDto>>;

public class UpdateDepartmentHandler : IRequestHandler<UpdateDepartmentCommand, ServiceResult<DepartmentDto>>
{
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;
    private readonly IAuditLogRepository _audit;

    public UpdateDepartmentHandler(IDepartmentRepository departments, IEngineerRepository engineers, IAuditLogRepository audit)
    {
        _departments = departments;
        _engineers = engineers;
        _audit = audit;
    }

    public async Task<ServiceResult<DepartmentDto>> Handle(UpdateDepartmentCommand cmd, CancellationToken ct)
    {
        var department = await _departments.GetByIdAsync(cmd.DepartmentId, ct);
        if (department is null)
            return ServiceResult<DepartmentDto>.Fail("NOT_FOUND", $"Department '{cmd.DepartmentId}' not found.");

        if (cmd.Name is not null)
        {
            if (string.IsNullOrWhiteSpace(cmd.Name))
                return ServiceResult<DepartmentDto>.Fail("VALIDATION_ERROR", "Name is required.");

            var existing = await _departments.GetByNameAsync(cmd.Name, ct);
            if (existing is not null && existing.Id != department.Id)
                return ServiceResult<DepartmentDto>.Fail("CONFLICT", $"A department named '{cmd.Name.Trim()}' already exists.");
        }

        if (cmd.HeadId is Guid headId && cmd.ClearHead != true
            && await TeamHead.ValidateAsync(headId, _engineers, ct) is { } problem)
            return ServiceResult<DepartmentDto>.Fail(problem.Code, problem.Message);

        if (cmd.Name is not null)
            department.Update(cmd.Name);

        if (cmd.ClearHead == true)
            department.SetHead(null);
        else if (cmd.HeadId.HasValue)
            department.SetHead(cmd.HeadId);

        // Cadence's own DP-01 blocks deactivation while a department has open directives -
        // deliberately not ported here: Pulse has no Directives feature yet (that's Phase 4), so
        // there is nothing to check against. Revisit this once Directives v2 is ported.
        string? auditAction = null;
        if (cmd.Deactivate == true && department.IsActive)
        {
            department.Deactivate();
            auditAction = "DEPARTMENT_DEACTIVATED";
        }
        else if (cmd.Deactivate == false && !department.IsActive)
        {
            department.Reactivate();
            auditAction = "DEPARTMENT_REACTIVATED";
        }

        await _departments.SaveChangesAsync(ct);

        if (auditAction is not null)
            await _audit.LogAsync(auditAction, cmd.ActorId, cmd.IpAddress,
                $"Department {department.Id} '{department.Name}' {(cmd.Deactivate == true ? "deactivated" : "reactivated")}", ct);
        else
            await _audit.LogAsync("DEPARTMENT_UPDATED", cmd.ActorId, cmd.IpAddress,
                $"Updated department {department.Id} '{department.Name}'", ct);

        string? headName = null;
        if (department.HeadId is Guid currentHeadId)
            headName = (await _engineers.GetByIdAsync(currentHeadId, ct))?.Name;

        return ServiceResult<DepartmentDto>.Ok(DepartmentDto.From(department, headName));
    }
}
