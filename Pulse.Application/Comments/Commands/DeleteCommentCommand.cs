using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;
using MediatR;

namespace Pulse.Application.Comments.Commands;

public record DeleteCommentCommand(Guid CommentId, Guid RequesterId, string RequesterRole) : IRequest<ServiceResult<Unit>>;

public class DeleteCommentHandler : IRequestHandler<DeleteCommentCommand, ServiceResult<Unit>>
{
    private readonly ITaskCommentRepository _comments;
    private readonly IRoleAccessResolver _roleAccess;

    public DeleteCommentHandler(ITaskCommentRepository comments, IRoleAccessResolver roleAccess)
    {
        _comments = comments;
        _roleAccess = roleAccess;
    }

    public async Task<ServiceResult<Unit>> Handle(DeleteCommentCommand request, CancellationToken ct)
    {
        var comment = await _comments.GetByIdAsync(request.CommentId, ct);
        if (comment is null)
            return ServiceResult<Unit>.Fail("NOT_FOUND", "Comment not found.");

        // Deleting your OWN comment is an unconditional grant, kept outside the resolved-scope
        // check entirely — same as every other assignee/author unconditional grant in this codebase.
        if (comment.AuthorId != request.RequesterId)
        {
            // RBAC port (RB-20): resolved "tasks.comment.delete" scope, not a role-name allowlist.
            var resolved = await _roleAccess.ResolveAsync(request.RequesterId, ct);
            var scope = resolved.TryGetValue("tasks.comment.delete", out var granted) ? granted : (Scope?)null;
            if (scope != Scope.Organisation)
                return ServiceResult<Unit>.Fail("FORBIDDEN", "You cannot delete this comment.");
        }

        await _comments.DeleteAsync(comment, ct);
        await _comments.SaveChangesAsync(ct);
        return ServiceResult<Unit>.Ok(Unit.Value);
    }
}
