using Pulse.Domain.Permissions;

namespace Pulse.Application.Auth;

/// <summary>
/// RBAC Phase 1, requirement RB-01 (sources/Cadence Specification Role-Based Access Control.docx,
/// section 6): the permission catalog — one entry per action, each naming the record scopes it can
/// apply at and the protection tier it carries at each. Pure data, read by nothing yet: this is the
/// vocabulary Phase 1's Role/Assignment records and RB-19's [RequiresPermission] (replacing
/// [RequiresCapability]) will be built on, not a behavior change on its own. Appendix A of the spec
/// maps each of today's 20 <see cref="CapabilityRegistry"/> keys onto one or more of these.
/// </summary>
public static class PermissionCatalog
{
    public enum Tier { Standard, Protected, Locked }

    public sealed record Permission(
        string Key,
        string Description,
        string Area,
        IReadOnlyDictionary<Scope, Tier> TierByScope)
    {
        public IReadOnlySet<Scope> AllowedScopes => TierByScope.Keys.ToHashSet();
    }

    private static Permission Uniform(string key, string description, string area, Tier tier, params Scope[] scopes) =>
        new(key, description, area, scopes.ToDictionary(s => s, _ => tier));

    public static readonly IReadOnlyDictionary<string, Permission> All = new Dictionary<string, Permission>
    {
        // ── 6.1 Tasks ───────────────────────────────────────────────────────────
        ["tasks.view"] = Uniform("tasks.view", "See tasks and task detail", "Tasks", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Department, Scope.Organisation),
        ["tasks.create"] = Uniform("tasks.create", "Create tasks in projects", "Tasks", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["tasks.edit"] = Uniform("tasks.edit", "Edit, move and reassign tasks", "Tasks", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Department, Scope.Organisation),
        ["tasks.delete"] = Uniform("tasks.delete", "Delete tasks", "Tasks", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["tasks.comment"] = Uniform("tasks.comment", "Comment on tasks", "Tasks", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Department, Scope.Organisation),
        // DeleteCommentHandler's real shape: deleting your OWN comment is an unconditional grant (kept
        // outside this permission entirely, same as every other "assignee/author" unconditional grant
        // in this codebase — see ScopedTaskAccessPolicy's doc comment) — this key covers only the
        // SECOND grant, deleting someone ELSE's comment, which TeamLeadOrAbove (10 roles, including all
        // 5 non-global heads) may do UNCONDITIONALLY, org-wide, with no task/project/team/department
        // realm check at all — unlike tasks.comment's own Team/Department/Organisation tiers (which
        // ARE realm-scoped, via CanAccessTaskAsync), so reusing that key here would be a real behavior
        // change, not a faithful translation. Organisation is the only scope this needs.
        ["tasks.comment.delete"] = Uniform("tasks.comment.delete", "Delete any comment, not just your own", "Tasks", Tier.Standard,
            Scope.Organisation),
        // DELIBERATELY NEVER SEEDED — checked directly against PrApprovalCommands/PrApprovalPolicy
        // (the real PR-approval gate) and confirmed, independently, twice (once in the original Phase 1
        // flat-bucket audit's "5 data-driven, not expressible as role+scope at all" bucket, once again
        // during RB-20 Phase 2's QaRejectionPolicy/PrApprovalPolicy/QaAssignmentPolicy investigation):
        // the real authority is a stored PER-RESOURCE delegate GUID, or the SPECIFIC resolved
        // department head(s) of the comment's/task's actual assignee — an identity match, not a role
        // tier — with HeadOfPmo/Executive as an unconditional override and TeamLeadOrAbove only as a
        // last-resort fallback when no head can be resolved. None of ApprovePrApproval/
        // RejectPrApproval/RequestPrApproval carry any [RequiresPermission]/[RequiresCapability] at
        // all; each controller action's own doc comment says "Authorization is data-driven ... not a
        // fixed role list." This key stays in the catalog as the spec's named placeholder for that
        // real behavior — it is not a bug or an oversight if it is never seeded. (departments.manage
        // and roles.assign are now built and seeded; directives.view/create/assign_department are
        // built and seeded as of Directives Phase B. directives.breakdown's real handlers now exist
        // too, as of Phase C — LinkTaskToDirectiveCommand/UnlinkTaskFromDirectiveCommand — but their
        // authorization turned out to be exactly this same shape: DirectivePolicy's data-driven
        // assignee-side check (is the actor THIS directive's assignee — a peer or the target
        // department's specific head), not a role-tier check this key's Department scope could seed
        // against. It stays unseeded on purpose, same reasoning as tasks.approve_pr. roles.view is
        // now built too — RolesController, seeded to Roles.UserManagementGlobalRoles.)
        ["tasks.approve_pr"] = Uniform("tasks.approve_pr", "Approve pull-request gates on tasks", "Tasks", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        // Scope was Department, Organisation — checked directly against LoanTaskHandler and found
        // wrong: the unrestricted set (Roles.HeadRoles + ProjectManager) gets Organisation, but the
        // only restricted role reachable at all (TeamLead — the controller's TeamLeadOrHeadOnly +
        // PmoOnly gate filters out everyone else) is compared against the task's CURRENT ASSIGNEE's
        // team, not a department — a Team-scope check, never Department.
        ["tasks.loan"] = Uniform("tasks.loan", "Lend a task to another team, or recall it", "Tasks", Tier.Standard,
            Scope.Team, Scope.Organisation),
        ["tasks.archive"] = Uniform("tasks.archive", "Archive and restore old tasks in bulk", "Tasks", Tier.Standard,
            Scope.Organisation),
        ["tasks.personal"] = Uniform("tasks.personal", "Keep personal tasks to log time against", "Tasks", Tier.Standard,
            Scope.Own),
        // PreviewAssignHandler takes no actor/role parameter at all and applies no access-policy check
        // whatsoever — a genuinely flat preview, distinct from tasks.edit/tasks.create's per-project
        // scoping, over the controller's own PmOrAbove set (9 roles, excludes team_lead).
        ["tasks.preview"] = Uniform("tasks.preview", "Preview the effect of reassigning a task before doing it", "Tasks", Tier.Standard,
            Scope.Organisation),

        // ── 6.2 Projects, epics and sprints ─────────────────────────────────────
        // Added Scope.Team after bucketing the resource-scoped permissions: ProjectAccessPolicy.
        // CanAccessProjectAsync's individual-contributor and team-lead branches are real, distinct
        // team-level visibility (their own team's / led team's projects) — narrower than a
        // department head's whole-department reach and wider than Own (which here means a personal
        // project, via Project.PersonalOwnerId). The catalog had no scope for it at all.
        ["projects.view"] = Uniform("projects.view", "See projects and their throughput", "Projects", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Department, Scope.Organisation),
        // Deliberately its own key, not projects.view: ListProjectsHandler never filters the list
        // itself (every project is always returned to every reachable role) — it only computes a
        // per-row canAccess flag the frontend uses to grey out a project it can't open. That's a
        // genuinely different shape from projects.view's single-resource access/deny, and the two
        // would disagree for Executive/HR/Accountant specifically (GetProjectHandler's unconditional
        // bypass reaches someone else's personal project; this handler's full-list branch has no such
        // nuance to misrepresent) — so this stays a single flat Organisation gate, not a reuse.
        ["projects.list"] = Uniform("projects.list", "List every project, annotated with which ones are actually open-able", "Projects", Tier.Standard,
            Scope.Organisation),
        ["projects.create"] = Uniform("projects.create", "Create projects", "Projects", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["projects.edit"] = Uniform("projects.edit", "Edit projects and their members", "Projects", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["projects.delete"] = Uniform("projects.delete", "Delete projects", "Projects", Tier.Standard,
            Scope.Organisation),
        ["projects.follow"] = Uniform("projects.follow", "Follow projects outside their own", "Projects", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["epics.manage"] = Uniform("epics.manage", "Create, edit and delete epics", "Projects", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["sprints.view"] = Uniform("sprints.view", "See sprints and boards", "Projects", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        // sprints.manage was split into sprints.create/sprints.manage (edit) after checking
        // CreateSprintHandler/UpdateSprintHandler directly: CreateSprintHandler has NO resource check
        // at all — any of the 5 SprintCreatorOrAbove roles creates a sprint for any project
        // org-wide — while UpdateSprintHandler calls CanAccessTeamAsync, which scopes HeadOfFunctional
        // (one of those same 5 roles, and the only one of them in DepartmentHeadRoles) down to
        // Department once the sprint already exists. Same role, wider reach on create than on edit —
        // the same shape as the earlier teams.manage split.
        ["sprints.create"] = Uniform("sprints.create", "Create sprints", "Projects", Tier.Standard,
            Scope.Organisation),
        ["sprints.manage"] = Uniform("sprints.manage", "Edit and close sprints", "Projects", Tier.Standard,
            Scope.Department, Scope.Organisation),
        // Added after auditing CapabilityRegistry.AnyHead: DeleteSprint is gated far wider (all 7
        // department heads) than sprints.manage's own capability (SprintCreatorOrAbove, 5 roles) —
        // and the department-vs-organisation split a given head gets isn't flat, it comes from
        // CanAccessTeamAsync's GlobalRoles ({ProductManager, ProjectManager, HeadOfPmo, HeadOfProduct}
        // — of which only HeadOfPmo/HeadOfProduct can even reach this AnyHead-gated endpoint) vs
        // DepartmentHeadRoles (the other five heads, each scoped to their own department's teams).
        ["sprints.delete"] = Uniform("sprints.delete", "Delete a sprint still in Planning status", "Projects", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["estimation.run"] = Uniform("estimation.run", "Run estimation sessions and retrospectives", "Projects", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        // RB-20 (Phase 2): added when SubmitVoteHandler was audited — it calls
        // ProjectAccessPolicy.CanAccessTaskAsync directly, same write-equivalent mechanism as
        // tasks.edit/tasks.comment, but genuinely isn't either of those (it mutates no task field
        // and isn't a comment) and estimation.run doesn't cover it (that's Team-Lead-or-above-only,
        // while voting is open to any task participant with no controller gate at all). Unlike
        // tasks.comment, SubmitVoteHandler has no Executive/HR/Accountant bypass of any kind, so
        // this reduces to one flat scope per role with no split needed.
        ["estimation.vote"] = Uniform("estimation.vote", "Vote in task estimation sessions", "Projects", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Department, Scope.Organisation),
        ["wiki.view"] = Uniform("wiki.view", "Read the wiki", "Projects", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["wiki.edit"] = Uniform("wiki.edit", "Edit the wiki", "Projects", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),

        // ── 6.3 Check-ins, time and wellbeing ───────────────────────────────────
        ["checkins.submit"] = Uniform("checkins.submit", "Submit daily check-ins; holders are expected to check in", "Check-ins and time", Tier.Standard,
            Scope.Own),
        // RB-20 (Phase 2): added when CheckInVisibility was audited — it's a different real method
        // than standup.view (the aggregate digest), governing per-engineer check-in visibility
        // (GetCheckInQuery/ListCheckInsQuery), with the exact same role shape as time.view (see
        // AddCheckinsViewPermissionSeed), not standup.view's.
        ["checkins.view"] = Uniform("checkins.view", "See individual engineers' check-ins", "Check-ins and time", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["standup.view"] = Uniform("standup.view", "See the standup digest", "Check-ins and time", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["time.log"] = Uniform("time.log", "Log time", "Check-ins and time", Tier.Standard,
            Scope.Own),
        ["time.view"] = Uniform("time.view", "See logged time", "Check-ins and time", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["pulse.view"] = Uniform("pulse.view", "See their own workload health", "Check-ins and time", Tier.Standard,
            Scope.Own),
        ["pulse.digest.view"] = Uniform("pulse.digest.view", "See the pulse digest", "Check-ins and time", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["performance.view"] = Uniform("performance.view", "See performance measures", "Check-ins and time", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Department, Scope.Organisation),
        ["engineers.view"] = Uniform("engineers.view", "See engineers' workload and capacity", "Check-ins and time", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),

        // ── 6.4 Feedback, escalations and alerts ────────────────────────────────
        ["feedback.submit"] = Uniform("feedback.submit", "Submit anonymous weekly feedback", "Feedback and alerts", Tier.Standard,
            Scope.Own),
        ["feedback.summary.view"] = Uniform("feedback.summary.view", "See the anonymised feedback summary by department", "Feedback and alerts", Tier.Protected,
            Scope.Department, Scope.Organisation),
        ["feedback.read"] = new("feedback.read", "Read anonymous feedback", "Feedback and alerts", new Dictionary<Scope, Tier>
        {
            [Scope.Department] = Tier.Protected,
            [Scope.Organisation] = Tier.Locked,
        }),
        // Added after auditing CapabilityRegistry.AnyHead: not in the spec's section 6 at all, but a
        // real, distinct write action (ReplyToFeedbackCommand) with its own real scope split, verified
        // directly in the handler — HeadOfPmo replies organisation-wide; every other head is hard-
        // restricted to their own department. (The handler also name-checks ProjectManager as
        // organisation-wide, but the controller attribute already excludes ProjectManager before the
        // handler ever runs, so that branch is dead code against today's real access.)
        ["feedback.reply"] = Uniform("feedback.reply", "Reply privately to a feedback submission", "Feedback and alerts", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["escalations.view"] = Uniform("escalations.view", "See escalated tasks", "Feedback and alerts", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        // Added after auditing CapabilityRegistry.AnyHead: GetThresholds/GetDepartmentThresholds are
        // gated by the full 7-role AnyHead (confirmed — neither handler narrows further, and
        // GetDepartmentThresholds returns every department's override, not just the caller's own),
        // not thresholds.manage's own HeadOfPmoOnly — the catalog had no separate read permission.
        ["thresholds.view"] = Uniform("thresholds.view", "See overwork and escalation thresholds", "Feedback and alerts", Tier.Standard,
            Scope.Organisation),
        ["thresholds.manage"] = Uniform("thresholds.manage", "Change overwork and escalation thresholds", "Feedback and alerts", Tier.Protected,
            Scope.Organisation),
        // Own: every TeamLeadOrAbove role can manage its OWN alert rules (Update/Delete check
        // OwnerEngineerId only, regardless of scope). Team/Organisation: a SECOND, independent
        // question — which team a Team-scoped rule may be CREATED against — RB-20 (Phase 2) cutover of
        // CreateAlertRuleHandler's own TeamLead-vs-unrestricted check, same real shape as tasks.loan
        // (Team = the team(s) you actually lead; Organisation = unrestricted; no Department tier, since
        // a non-global head is unrestricted here too — CreateAlertRuleCommand's own doc comment).
        ["alerts.manage"] = Uniform("alerts.manage", "Set up personal metric alerts", "Feedback and alerts", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Organisation),
        // Team was already listed (reserved for a future "see your team's automations" list feature,
        // not yet built) but deliberately left unseeded. Organisation added alongside RB-20 (Phase 2)'s
        // cutover of CreateAutomationRuleHandler's identical TeamLead-vs-unrestricted check — same
        // reasoning as alerts.manage above.
        ["automations.manage"] = Uniform("automations.manage", "Set up automations", "Feedback and alerts", Tier.Standard,
            Scope.Own, Scope.Team, Scope.Organisation),
        ["notifications.receive"] = Uniform("notifications.receive", "Receive in-app notifications and set preferences", "Feedback and alerts", Tier.Standard,
            Scope.Own),
        // CleanupOrphanedEscalationNotificationsHandler takes no actor/role parameter at all — flat by
        // construction, and a genuinely destructive bulk-delete over every org-wide escalation
        // notification, so Protected like thresholds.manage/roles.manage/departments.manage rather than
        // Standard. Unlike OrgSnapshotController (explicitly TEMPORARY, scheduled for deletion), this
        // endpoint has no expiry and stays indefinitely as an idempotent ops tool — worth a real key.
        ["notifications.cleanup"] = Uniform("notifications.cleanup", "Clean up orphaned escalation notifications", "Feedback and alerts", Tier.Protected,
            Scope.Organisation),

        // ── 6.5 Reports and directives ──────────────────────────────────────────
        ["reports.view"] = Uniform("reports.view", "See reports", "Reports and directives", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["reports.weekly.view"] = Uniform("reports.weekly.view", "Read weekly reports", "Reports and directives", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        // Scope was Team, Department only — checked directly against WeeklyReportAssembler.
        // AuthorizeWriteAsync and found wrong: HeadOfPmo/HeadOfProduct (reachable — the weekly report
        // write endpoints are all gated TeamLeadOrAbove, which includes both) get an unconditional
        // Ok for any team, Organisation scope, same reach WeeklyReportAssembler.ResolveTeamAsync
        // already gives them for reading.
        ["reports.weekly.edit"] = Uniform("reports.weekly.edit", "Write the weekly report", "Reports and directives", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["reports.leadership.view"] = Uniform("reports.leadership.view", "See the Leadership Report", "Reports and directives", Tier.Standard,
            Scope.Department, Scope.Organisation),
        // SetReportingBaselineHandler takes no role parameter and applies no access check — flat by
        // construction, not omission (ReportingBaseline is one org-wide setting, nothing to scope
        // narrower than Organisation). Protected, same tier as thresholds.manage: it's the same shape
        // of org-wide admin config, gated to the same kind of narrow PMO-only audience.
        ["reports.baseline.manage"] = Uniform("reports.baseline.manage", "Set or clear the reporting baseline date", "Reports and directives", Tier.Protected,
            Scope.Organisation),
        // GetOrgTrendHandler's query carries no caller identity at all — flat by construction. Distinct
        // role set from reports.baseline.manage (Executive/HR vs HeadOfPmo/ProjectManager, zero overlap)
        // and from reports.view's own Organisation tier (which would over-grant: it also admits
        // head_of_product, product_manager and accountant, none of whom reach this endpoint).
        ["reports.org_trend.view"] = Uniform("reports.org_trend.view", "See the org-wide 6-week delivery and escalation trend", "Reports and directives", Tier.Standard,
            Scope.Organisation),
        ["directives.view"] = Uniform("directives.view", "See directives", "Reports and directives", Tier.Standard,
            Scope.Own, Scope.Department, Scope.Organisation),
        ["directives.create"] = Uniform("directives.create", "Create directives for executives", "Reports and directives", Tier.Standard,
            Scope.Organisation),
        ["directives.assign_department"] = Uniform("directives.assign_department", "Assign directives to departments", "Reports and directives", Tier.Standard,
            Scope.Organisation),
        ["directives.breakdown"] = Uniform("directives.breakdown", "Accept directives and break them down into tasks", "Reports and directives", Tier.Standard,
            Scope.Department),

        // ── 6.6 People, access and system ───────────────────────────────────────
        ["users.view"] = Uniform("users.view", "See users", "People and access", Tier.Standard,
            Scope.Team, Scope.Department, Scope.Organisation),
        ["users.manage"] = Uniform("users.manage", "Create, edit and deactivate users", "People and access", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["roles.view"] = Uniform("roles.view", "See roles and what they allow", "People and access", Tier.Standard,
            Scope.Organisation),
        ["roles.manage"] = Uniform("roles.manage", "Create and edit roles", "People and access", Tier.Protected,
            Scope.Organisation),
        // Split out of UpdateUserCommand/users.manage 2026-12-08 — see AssignRoleCommand. Reuses the
        // exact same reachable role set as users.manage (UserManagementScope.ResolveAsync, parameterized
        // by permission key), since nothing changes about WHO may assign a role, only that it's now its
        // own explicit, separately-audited action per the spec.
        ["roles.assign"] = Uniform("roles.assign", "Give people roles, or take them away", "People and access", Tier.Standard,
            Scope.Department, Scope.Organisation),
        // teams.manage was split into teams.create/teams.edit after checking TeamManagementScope: the
        // SAME role gets a different scope depending on the action for two roles — ProductManager is
        // Organisation on create but has no edit access at all (not in TeamManagementScope.
        // DepartmentHeads), and HeadOfProduct is Organisation on create (it's also a LegacyCreator)
        // but only Department on edit. A single role→scope row per permission can't express that.
        ["teams.create"] = Uniform("teams.create", "Create teams", "People and access", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["teams.edit"] = Uniform("teams.edit", "Edit teams", "People and access", Tier.Standard,
            Scope.Department, Scope.Organisation),
        // GetTeamHandler has no access check at all — a single flat gate matching its own controller
        // capability (PmOrAbove) exactly. Deliberately a separate key from teams.list below: their
        // reachable role sets genuinely differ (PmOrAbove alone here; PmOrAbove plus the three
        // read-only capabilities there), and reusing one key for both would either widen or narrow
        // somebody's real access the moment either endpoint cut over.
        ["teams.view"] = Uniform("teams.view", "View a single team's details", "People and access", Tier.Standard,
            Scope.Organisation),
        // ListTeamsHandler never filters the team list itself (every team is always returned to every
        // reachable role) — it only nulls a few fields (lead/head name, member count) for teams outside
        // the caller's own department. That field-masking is independent of whether the request
        // succeeds at all, so a single flat Organisation gate represents the real access correctly;
        // the masking stays entirely inside the handler, same principle as projects.list above.
        ["teams.list"] = Uniform("teams.list", "List every team, with detail limited to your own department where masked", "People and access", Tier.Standard,
            Scope.Organisation),
        ["departments.manage"] = Uniform("departments.manage", "Create and edit departments and set heads", "People and access", Tier.Protected,
            Scope.Organisation),
        // import.run was split into three after auditing CapabilityRegistry.AnyHead — it conflated
        // three genuinely different real gates, verified directly against every ImportController
        // action: projects/backlog → PmoOnly (2 roles); tasks → no method-level override at all, so
        // it falls through to the controller's own class-level PmOrAbove (9 roles) — not even
        // mentioned in the old import.run description; users → AnyHead (7 roles, notably NOT
        // ProjectManager/ProductManager, unlike the other two).
        ["import.projects"] = Uniform("import.projects", "Bulk-import projects and backlog", "People and access", Tier.Standard,
            Scope.Organisation),
        ["import.tasks"] = Uniform("import.tasks", "Bulk-import tasks", "People and access", Tier.Standard,
            Scope.Organisation),
        // Cadence's own catalog declares this Organisation-only, but its real gate (per its own doc
        // comment, "users → AnyHead (7 roles...)") admits all 7 department-head-tier roles, and its
        // actual seeded role_permissions data grants 5 of those 7 Department scope, not Organisation
        // — a latent mismatch in Cadence itself, dormant only because that endpoint was never cut
        // over to [RequiresPermission] there. Fixed here to match the real data and gate.
        ["import.users"] = Uniform("import.users", "Bulk-import users", "People and access", Tier.Standard,
            Scope.Department, Scope.Organisation),
        ["audit.view"] = Uniform("audit.view", "See the audit log", "People and access", Tier.Protected,
            Scope.Organisation),
        ["emails.manage"] = Uniform("emails.manage", "See and retry failed emails", "People and access", Tier.Standard,
            Scope.Organisation),
        ["jobs.view"] = Uniform("jobs.view", "See the background jobs dashboard", "People and access", Tier.Protected,
            Scope.Organisation),
    };
}
