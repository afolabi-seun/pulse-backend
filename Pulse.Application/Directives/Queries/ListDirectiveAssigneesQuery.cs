using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using MediatR;

namespace Pulse.Application.Directives.Queries;

public record DirectiveAssigneeDto(Guid Id, string Name);

public record ListDirectiveAssigneesQuery : IRequest<ServiceResult<IReadOnlyList<DirectiveAssigneeDto>>>;

public class ListDirectiveAssigneesHandler
    : IRequestHandler<ListDirectiveAssigneesQuery, ServiceResult<IReadOnlyList<DirectiveAssigneeDto>>>
{
    private readonly IEngineerRepository _engineers;

    public ListDirectiveAssigneesHandler(IEngineerRepository engineers) => _engineers = engineers;

    public async Task<ServiceResult<IReadOnlyList<DirectiveAssigneeDto>>> Handle(ListDirectiveAssigneesQuery query, CancellationToken ct)
    {
        IReadOnlyList<DirectiveAssigneeDto> assignees = (await DirectiveAssignees.ListAsync(_engineers, ct))
            .Select(e => new DirectiveAssigneeDto(e.Id, e.Name))
            .ToList();

        return ServiceResult<IReadOnlyList<DirectiveAssigneeDto>>.Ok(assignees);
    }
}
