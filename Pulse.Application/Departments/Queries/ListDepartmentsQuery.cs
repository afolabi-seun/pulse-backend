using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.Departments.Queries;

public record ListDepartmentsQuery : IRequest<ServiceResult<IReadOnlyList<DepartmentDto>>>;

public class ListDepartmentsHandler : IRequestHandler<ListDepartmentsQuery, ServiceResult<IReadOnlyList<DepartmentDto>>>
{
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;

    public ListDepartmentsHandler(IDepartmentRepository departments, IEngineerRepository engineers)
    {
        _departments = departments;
        _engineers = engineers;
    }

    public async Task<ServiceResult<IReadOnlyList<DepartmentDto>>> Handle(ListDepartmentsQuery query, CancellationToken ct)
    {
        var departments = await _departments.ListAllAsync(ct);
        var headIds = departments.Where(d => d.HeadId.HasValue).Select(d => d.HeadId!.Value).Distinct().ToList();
        var headNames = headIds.Count > 0
            ? (await _engineers.GetByIdsAsync(headIds, ct)).ToDictionary(e => e.Id, e => e.Name)
            : new Dictionary<Guid, string>();

        var dtos = departments
            .Select(d => DepartmentDto.From(d, d.HeadId.HasValue && headNames.TryGetValue(d.HeadId.Value, out var n) ? n : null))
            .ToList();

        return ServiceResult<IReadOnlyList<DepartmentDto>>.Ok(dtos);
    }
}
