using Pulse.Application.Directives;
using Pulse.Application.Alerts;
using Pulse.Application.Automations;
using Pulse.Application.CheckIns;
using Pulse.Application.Escalations;
using Pulse.Application.Estimation;
using Pulse.Application.Tasks;
using Pulse.Application.Overwork;
using Pulse.Application.RoleManagement;
using Pulse.Application.Vitals;
using Pulse.Application.TimeEntries;
using Hangfire;

namespace Pulse.Infrastructure.BackgroundJobs;

/// <summary>Recurring schedules. Every job runs once per organization through OrganizationJobRunner, which
/// fans out one child job per active org; job ids and schedules are unchanged, so AddOrUpdate replaces the
/// existing single-run entries in place.</summary>
public static class HangfireJobRegistrar
{
    public static void RegisterRecurringJobs(IRecurringJobManager manager)
    {
        manager.AddOrUpdate<OrganizationJobRunner<EscalationScanner>>(
            "escalation-scanner",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "*/30 * * * *");

        manager.AddOrUpdate<OrganizationJobRunner<EstimateApprovalEscalationScanner>>(
            "estimate-approval-escalation-scanner",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "*/30 * * * *");

        manager.AddOrUpdate<OrganizationJobRunner<AlertRuleScanner>>(
            "alert-rule-scanner",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "*/30 * * * *");

        manager.AddOrUpdate<OrganizationJobRunner<AutomationRuleScanner>>(
            "automation-rule-scanner",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "*/30 * * * *");

        // 08:00 weekdays — morning reminder for engineers who haven't checked in yet
        manager.AddOrUpdate<OrganizationJobRunner<CheckInReminderJob>>(
            "check-in-reminder",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 8 * * 1-5");

        // 18:00 weekdays — end-of-day nudge for engineers still missing a check-in
        manager.AddOrUpdate<OrganizationJobRunner<CheckInNudgeJob>>(
            "check-in-nudge",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 18 * * 1-5");

        // 09:00 every Friday — weekly vitals prompt
        manager.AddOrUpdate<OrganizationJobRunner<WeeklyVitalsPromptJob>>(
            "weekly-vitals-prompt",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 9 * * 5");

        // 09:00 weekdays — overwork digest to team leads (own team), PMs (org-wide), PMO (rolled-up count)
        manager.AddOrUpdate<OrganizationJobRunner<OverworkDigestJob>>(
            "overwork-digest",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 9 * * 1-5");

        // 09:00 weekdays — one digest per department head / PMO member of the tasks that reached their due-date stage since the last one
        manager.AddOrUpdate<OrganizationJobRunner<EscalationDigestJob>>(
            "escalation-digest",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 9 * * 1-5");

        // 09:00 weekdays — tasks paused for a week or more are raised with the team lead, department heads and PMO to resume or reassign
        manager.AddOrUpdate<OrganizationJobRunner<PausedTaskReminderJob>>(
            "paused-task-reminder",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 9 * * 1-5");

        // 09:00 daily — RB-05: warns both the holder and the assigner 3 days before an end-dated role expires
        manager.AddOrUpdate<OrganizationJobRunner<RoleAssignmentExpiryReminderJob>>(
            "role-assignment-expiry-reminder",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 9 * * *");

        // 02:00 daily — closes role requests nobody decided within 7 days
        manager.AddOrUpdate<OrganizationJobRunner<RoleAssignmentRequestExpiryJob>>(
            "role-assignment-request-expiry",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 2 * * *");

        // 02:05 daily — closes permission grant requests nobody decided within 7 days
        manager.AddOrUpdate<OrganizationJobRunner<PermissionGrantRequestExpiryJob>>(
            "permission-grant-request-expiry",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "5 2 * * *");

        // 09:00 daily — directives due in 3 days or today, and newly overdue ones
        manager.AddOrUpdate<OrganizationJobRunner<DirectiveReminderJob>>(
            "directive-reminder",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 9 * * *");

        // 16:00 Friday — weekly reminder for eligible roles who haven't logged any hours this week
        manager.AddOrUpdate<OrganizationJobRunner<TimeEntryReminderJob>>(
            "time-entry-reminder",
            r => r.RunForAllOrganizationsAsync(CancellationToken.None),
            "0 16 * * 5");
    }
}
