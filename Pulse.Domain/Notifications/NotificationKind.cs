namespace Pulse.Domain.Notifications;

public static class NotificationKind
{
    public const string CheckInReminder    = "checkin_reminder";
    /// <summary>The Friday email reminding people who haven't logged hours this week. Email only.</summary>
    public const string TimeEntryReminder  = "time_entry_reminder";
    public const string EscalationT3      = "escalation_t3";
    public const string EscalationT1      = "escalation_t1";
    public const string EscalationOverdue = "escalation_overdue";
    /// <summary>One daily alert to a department head or the PMO listing the tasks that reached their stage since the last digest, instead of one alert per
    /// task. See EscalationDigestJob.</summary>
    public const string EscalationDigest  = "escalation_digest";
    /// <summary>One alert to a task's team lead, department heads and the PMO listing tasks that have sat paused for a week or more, so
    /// somebody decides to resume or reassign them. See PausedTaskReminderJob.</summary>
    public const string PausedTaskReminder = "paused_task_reminder";
    public const string BlockerFlagged    = "blocker_flagged";
    public const string WeeklyVitalsPrompt  = "weekly_vitals_prompt";
    public const string WeeklyReportReady  = "weekly_report_ready";
    public const string PasswordReset     = "password_reset";
    public const string AccountLocked     = "account_locked";
    public const string QaRejected        = "qa_rejected";
    /// <summary>Sent to a task's assignee when QA proposes a rejection but hasn't confirmed it —
    /// the task stays in QA; a response can be submitted before it's confirmed as a real iteration.
    /// See ProposeQaRejectionCommand.</summary>
    public const string QaRejectionProposed = "qa_rejection_proposed";
    /// <summary>Sent to the QA reviewer who proposed a rejection once the assignee responds to it.
    /// See RespondToQaRejectionCommand.</summary>
    public const string QaRejectionResponded = "qa_rejection_responded";
    /// <summary>Sent to a task's assignee when QA withdraws a proposed rejection instead of
    /// confirming it — the task stays in QA, no iteration counted. See WithdrawQaRejectionCommand.</summary>
    public const string QaRejectionWithdrawn = "qa_rejection_withdrawn";
    public const string QaAccepted        = "qa_accepted";
    public const string QaUnassigned      = "qa_unassigned";
    public const string TaskUnblocked     = "task_unblocked";
    public const string TaskAssigned      = "task_assigned";
    public const string TaskLoaned        = "task_loaned";
    public const string TaskRecalled      = "task_recalled";
    public const string SubtaskLoaned     = "subtask_loaned";
    public const string SubtaskRecalled   = "subtask_recalled";
    public const string OverworkDigest    = "overwork_digest";
    public const string Mentioned         = "mentioned";
    /// <summary>Sent to a task's assignee and creator when an Executive comments on it — executives are read-only everywhere else, so a comment
    /// is how they give direction, and it would otherwise go unseen unless they @mention someone. See AddCommentHandler.</summary>
    public const string ExecutiveCommented = "executive_commented";
    public const string AlertRuleTriggered = "alert_rule_triggered";
    /// <summary>Sent to a task's previous assignee when AutomationRuleScanner reassigns it away from
    /// them for having sat Blocked too long — distinct from TaskAssigned, which goes to the new
    /// assignee (the team lead) instead.</summary>
    public const string AutomationTaskReassigned = "automation_task_reassigned";
    /// <summary>Sent to a task's previous assignee when a human (Team Lead or above) returns their
    /// Active task to the Backlog via ReturnTaskToBacklogCommand — a manual deprioritization, not
    /// the automation's own AutomationTaskReassigned kind.</summary>
    public const string TaskReturnedToBacklog = "task_returned_to_backlog";
    /// <summary>Sent to a task's assignee's department head(s) once a Team Lead+ submits a
    /// Planning-Poker estimate for approval. See SubmitEstimateForApprovalCommand.</summary>
    public const string EstimateApprovalRequested = "estimate_approval_requested";
    /// <summary>Sent to whoever submitted the estimate once a department head approves it and the
    /// points land on the task. See ApproveEstimateCommand.</summary>
    public const string EstimateApproved = "estimate_approved";
    /// <summary>Sent to whoever submitted the estimate once a department head rejects it — the
    /// session stays open (votes intact) for the team to resubmit. See RejectEstimateCommand.</summary>
    public const string EstimateRejected = "estimate_rejected";
    /// <summary>Sent to the department head(s) when a pending estimate's Team Lead grace period
    /// elapses with no action — the Team Lead keeps approval rights too, this is a backstop, not a
    /// handoff. See EstimateApprovalEscalationScanner.</summary>
    public const string EstimateApprovalEscalated = "estimate_approval_escalated";
    /// <summary>Sent to a feedback submitter when a department head replies privately — never
    /// visible to anyone else. See ReplyToFeedbackCommand.</summary>
    public const string FeedbackReplied = "feedback_replied";
    /// <summary>Sent to a task's assignee's department head(s) once a PR is submitted for approval.
    /// See RequestPrApprovalCommand.</summary>
    public const string PrApprovalRequested = "pr_approval_requested";
    /// <summary>Sent to whoever requested PR approval once it's approved and the task's PR-approval
    /// gate clears. See ApprovePrApprovalCommand.</summary>
    public const string PrApprovalApproved = "pr_approval_approved";
    /// <summary>Sent to whoever requested PR approval once it's rejected — the pending request and
    /// PR link are cleared, so they resubmit with a fresh link. See RejectPrApprovalCommand.</summary>
    public const string PrApprovalRejected = "pr_approval_rejected";
    /// <summary>Sent to the engineer a pending PR-approval request is explicitly handed to, e.g.
    /// because the assignee's department head is unavailable. See ReassignPrApproverCommand.</summary>
    public const string PrApprovalReassigned = "pr_approval_reassigned";
    /// <summary>RB-05: sent to both the role holder and whoever assigned it, 3 days before an
    /// end-dated RoleAssignment expires. See RoleAssignmentExpiryReminderJob.</summary>
    public const string RoleAssignmentExpiringSoon = "role_assignment_expiring_soon";
    /// <summary>Sent to the other approvers when a sensitive role is asked for.</summary>
    public const string RoleAssignmentRequested = "role_assignment_requested";
    /// <summary>Sent to the requester once their role request is approved.</summary>
    public const string RoleAssignmentApproved = "role_assignment_approved";
    /// <summary>Sent to the requester once their role request is rejected.</summary>
    public const string RoleAssignmentRejected = "role_assignment_rejected";
    /// <summary>Sent to the requester when their role request lapses undecided.</summary>
    public const string RoleAssignmentExpired = "role_assignment_expired";
    /// <summary>Sent to the other approvers when a sensitive permission is asked for on a role.</summary>
    public const string PermissionGrantRequested = "permission_grant_requested";
    /// <summary>Sent to the requester once their permission request is approved.</summary>
    public const string PermissionGrantApproved = "permission_grant_approved";
    /// <summary>Sent to the requester once their permission request is rejected.</summary>
    public const string PermissionGrantRejected = "permission_grant_rejected";
    /// <summary>Sent to the requester when their permission request lapses undecided.</summary>
    public const string PermissionGrantExpired = "permission_grant_expired";
    /// <summary>Sent to a directive's assignee (a peer) or the target department's head when it's
    /// first assigned, or reassigned to a new one. NT-01. See CreateDirectiveCommand,
    /// AssignDirectiveToDepartmentsCommand and ReassignDirectiveCommand's siblings.</summary>
    public const string DirectiveAssigned = "directive_assigned";
    /// <summary>Sent to the assigner when the assignee accepts. NT-02. See AcceptDirectiveCommand.</summary>
    public const string DirectiveAccepted = "directive_accepted";
    /// <summary>Sent to the assigner when the assignee asks for clarification. NT-02. See
    /// RequestDirectiveClarificationCommand.</summary>
    public const string DirectiveNeedsClarification = "directive_needs_clarification";
    /// <summary>Sent to the assignee side once the assigner answers a clarification request. See
    /// AnswerDirectiveClarificationCommand.</summary>
    public const string DirectiveClarificationAnswered = "directive_clarification_answered";
    /// <summary>Sent to the assigner when the assignee marks a directive done. NT-02. See
    /// MarkDirectiveDoneCommand.</summary>
    public const string DirectiveDone = "directive_done";
    /// <summary>Sent to the assignee side when the assigner cancels. See CancelDirectiveCommand.</summary>
    public const string DirectiveCancelled = "directive_cancelled";
    /// <summary>BD-08: sent to a directive's assignee side once every task linked to it is Done —
    /// a prompt, not an automatic close (decision 4: the head confirms it's done). See
    /// DirectiveProgressNotifier.</summary>
    public const string DirectiveAllLinkedTasksDone = "directive_all_linked_tasks_done";
    /// <summary>NT-03: sent to both the assigner and the assignee side, 3 days before a directive's
    /// due date and again on the due date itself. See DirectiveReminderJob.</summary>
    public const string DirectiveDueDateReminder = "directive_due_date_reminder";
    /// <summary>NT-02: sent to the assigner once a directive becomes overdue — once, not re-sent
    /// every day it stays overdue. See DirectiveReminderJob.</summary>
    public const string DirectiveOverdue = "directive_overdue";
}
