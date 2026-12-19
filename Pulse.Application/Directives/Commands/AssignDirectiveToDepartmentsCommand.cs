using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Notifications;
using Pulse.Domain.Common;
using Pulse.Domain.Departments;
using Pulse.Domain.Directives;
using MediatR;

namespace Pulse.Application.Directives.Commands;

/// <summary>DR-02: the Operating Executive assigns a directive to one or more departments — one
/// copy per department, sharing a batch id so the assigner's UI groups them. Reachable only via
/// directives.assign_department at Organisation scope (Operating Executive only), enforced by
/// DirectivesController's [RequiresPermission] attribute.</summary>
public record AssignDirectiveToDepartmentsCommand(
    string Title, string? Description, string? SuccessCriteria,
    IReadOnlyList<Guid> DepartmentIds, DateOnly DueDate, DirectivePriority Priority,
    Guid ActorId, string? IpAddress) : IRequest<ServiceResult<IReadOnlyList<DirectiveDto>>>;

public class AssignDirectiveToDepartmentsHandler : IRequestHandler<AssignDirectiveToDepartmentsCommand, ServiceResult<IReadOnlyList<DirectiveDto>>>
{
    private readonly IDirectiveRepository _directives;
    private readonly IDepartmentRepository _departments;
    private readonly IEngineerRepository _engineers;
    private readonly IAuditLogRepository _audit;
    private readonly INotificationDispatcher _dispatcher;
    private readonly IAppSettings _settings;

    public AssignDirectiveToDepartmentsHandler(
        IDirectiveRepository directives, IDepartmentRepository departments, IEngineerRepository engineers,
        IAuditLogRepository audit, INotificationDispatcher dispatcher, IAppSettings settings)
    {
        _directives = directives;
        _departments = departments;
        _engineers = engineers;
        _audit = audit;
        _dispatcher = dispatcher;
        _settings = settings;
    }

    public async Task<ServiceResult<IReadOnlyList<DirectiveDto>>> Handle(AssignDirectiveToDepartmentsCommand cmd, CancellationToken ct)
    {
        var departmentIds = cmd.DepartmentIds.Distinct().ToList();
        if (departmentIds.Count == 0)
            return ServiceResult<IReadOnlyList<DirectiveDto>>.Fail("VALIDATION_ERROR", "At least one department is required.");

        var departments = new List<Department>();
        foreach (var id in departmentIds)
        {
            var department = await _departments.GetByIdAsync(id, ct);
            if (department is null)
                return ServiceResult<IReadOnlyList<DirectiveDto>>.Fail("NOT_FOUND", $"Department '{id}' not found.");
            if (!department.IsActive)
                return ServiceResult<IReadOnlyList<DirectiveDto>>.Fail("BUSINESS_RULE_VIOLATION", $"Department '{department.Name}' is not active.");
            if (department.HeadId is null)
                return ServiceResult<IReadOnlyList<DirectiveDto>>.Fail("BUSINESS_RULE_VIOLATION", $"Department '{department.Name}' has no head and cannot receive directives.");
            departments.Add(department);
        }

        var batchId = Guid.NewGuid();
        var created = new List<Directive>();
        try
        {
            foreach (var department in departments)
                created.Add(Directive.CreateForDepartment(
                    cmd.Title, cmd.Description, cmd.SuccessCriteria, cmd.ActorId, department.Id, batchId, cmd.DueDate, cmd.Priority));
        }
        catch (DomainException ex)
        {
            return ServiceResult<IReadOnlyList<DirectiveDto>>.Fail("VALIDATION_ERROR", ex.Message);
        }

        foreach (var directive in created)
            await _directives.AddAsync(directive, ct);
        await _directives.SaveChangesAsync(ct);

        await _audit.LogAsync("DIRECTIVE_ASSIGNED_TO_DEPARTMENTS", cmd.ActorId, cmd.IpAddress,
            $"Directive '{cmd.Title}' assigned to {departments.Count} department(s) (batch {batchId}): {string.Join(", ", departments.Select(d => d.Name))}.", ct);

        foreach (var directive in created)
        {
            var department = departments.First(d => d.Id == directive.AssignedToDepartmentId);
            var head = await _engineers.GetByIdAsync(department.HeadId!.Value, ct);
            if (head is not null)
                await DirectiveNotifications.NotifyAssignedAsync(directive, head, cmd.ActorId, _engineers, _dispatcher, _settings, ct);
        }

        return ServiceResult<IReadOnlyList<DirectiveDto>>.Ok(await DirectiveNaming.ToDtosAsync(created, _engineers, _departments, ct));
    }
}
