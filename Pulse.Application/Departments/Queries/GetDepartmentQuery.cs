using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.Departments.Queries;

public record GetDepartmentQuery(Guid DepartmentId) : IRequest<ServiceResult<DepartmentDto>>;

public class GetDepartmentHandler : IRequestHandler<GetDepartmentQuery, ServiceResult<DepartmentDto>>
{
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;

    public GetDepartmentHandler(IDepartmentRepository departments, IEngineerRepository engineers)
    {
        _departments = departments;
        _engineers = engineers;
    }

    public async Task<ServiceResult<DepartmentDto>> Handle(GetDepartmentQuery query, CancellationToken ct)
    {
        var department = await _departments.GetByIdAsync(query.DepartmentId, ct);
        if (department is null)
            return ServiceResult<DepartmentDto>.Fail("NOT_FOUND", $"Department '{query.DepartmentId}' not found.");

        string? headName = null;
        if (department.HeadId is Guid headId)
            headName = (await _engineers.GetByIdAsync(headId, ct))?.Name;

        return ServiceResult<DepartmentDto>.Ok(DepartmentDto.From(department, headName));
    }
}
