using Pulse.Application.Auth;
using Pulse.Domain.Permissions;
using FluentAssertions;
using static Pulse.Application.Auth.PermissionCatalog;

namespace Pulse.UnitTests.Auth;

public class PermissionCatalogTests
{
    [Fact]
    public void Every_permission_has_a_non_empty_description()
    {
        // RB-01's "Done when" ties this to the future Roles screen and a build check; this is that
        // check's Phase 1 stand-in, since there is no Roles screen yet to fail.
        All.Values.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.Description));
    }

    [Fact]
    public void Every_permission_key_matches_its_own_dictionary_key_and_is_lowercase_dot_separated()
    {
        All.Should().OnlyContain(kv => kv.Key == kv.Value.Key);
        All.Keys.Should().OnlyContain(k => !k.Any(char.IsUpper) && !k.Contains(' '));
    }

    [Fact]
    public void Every_permission_allows_at_least_one_scope()
    {
        All.Values.Should().OnlyContain(p => p.AllowedScopes.Count > 0);
    }

    [Fact]
    public void Every_permission_has_an_area()
    {
        All.Values.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.Area));
    }

    [Fact]
    public void Catalog_has_exactly_the_71_permissions_the_spec_plus_real_code_audit_findings()
    {
        // 55 from the spec's section 6, +5 found auditing CapabilityRegistry.AnyHead against real
        // controllers (thresholds.view, feedback.reply, sprints.delete, import.projects/tasks/users
        // replacing the single import.run: net +3), +1 found auditing TeamManagementScope
        // (teams.create/teams.edit replacing the single teams.manage: net +1), +1 found auditing
        // CreateSprintHandler/UpdateSprintHandler (sprints.create/sprints.manage replacing the single
        // sprints.manage: net +1), +3 found auditing ListProjectsHandler/ListTeamsHandler/GetTeamHandler
        // during the [RequiresPermission] cutover — projects.list, teams.view and teams.list, each its
        // own key rather than reusing projects.view/one shared teams key, since none of these three
        // handlers' real access shape (list-filtering, field-masking, or a flatly narrower reachable
        // set) matches an existing key's proven mechanic without either widening or narrowing somebody's
        // real access, +1 found auditing TasksController.PreviewAssign (tasks.preview) during the same
        // cutover — PreviewAssignHandler applies no access-policy check at all, a flat shape distinct
        // from tasks.edit/tasks.create's per-project scoping, over a 9-role (PmOrAbove) set neither of
        // those is seeded for. BulkReassign/BulkStatusChange/BulkCreateTasks, audited the same day,
        // needed no new key — they reuse tasks.edit/tasks.create's existing seeds at a stricter
        // Department floor instead (see TasksBulkOperationsRoleSeedParityTests). +2 found auditing
        // ReportsController.SetReportingBaseline/GetOrgTrend — reports.baseline.manage (PmoOnly, 2 roles)
        // and reports.org_trend.view (ExecutiveRead ∪ HrRead, 2 roles), each flat by construction (neither
        // handler takes a role parameter it could narrow by) and each a role set disjoint from the other
        // and from reports.view's own Organisation tier, so neither can reuse an existing key. +1 found
        // auditing NotificationsController.CleanupOrphanedEscalations — notifications.cleanup
        // (HeadOfPmoOnly, 1 role), also flat by construction (its command carries no fields at all), given
        // a real key rather than left capability-only since, unlike OrgSnapshotController, it has no
        // expiry. +1 found auditing SubmitVoteHandler during the RB-20 Phase 2 tasks.edit cutover —
        // estimation.vote, since it calls the same CanAccessTaskAsync mechanism as tasks.edit/
        // tasks.comment but is genuinely neither of those and estimation.run doesn't cover voting
        // itself (TeamLeadOrAbove-only; voting is open to any task participant). +1 found auditing
        // CheckInVisibility during the RB-20 Phase 2 check-in/time visibility cutover — checkins.view,
        // since GetCheckInQuery/ListCheckInsQuery's real per-engineer visibility rule is a different
        // method than standup.view's aggregate digest, with the exact same role shape as time.view.
        // +1 found auditing DeleteCommentHandler during the RB-20 Phase 2 cutover — tasks.comment.delete,
        // since the real "delete someone else's comment" grant is an unconditional, org-wide
        // TeamLeadOrAbove classification with no task/project realm check at all, unlike tasks.comment's
        // own Team/Department/Organisation tiers (which ARE realm-scoped via CanAccessTaskAsync).
        // A change here is a deliberate catalog edit, not an accident — bump this with the edit.
        All.Should().HaveCount(72);
    }

    [Fact]
    public void Feedback_read_is_Protected_at_Department_but_Locked_at_Organisation()
    {
        // The one permission with a different tier per scope — worth its own assertion since Uniform()
        // (every other entry) can't even express this; a regression here would be a real design break,
        // not a typo.
        var feedbackRead = All["feedback.read"];
        feedbackRead.TierByScope[Scope.Department].Should().Be(Tier.Protected);
        feedbackRead.TierByScope[Scope.Organisation].Should().Be(Tier.Locked);
    }

    [Theory]
    [InlineData("roles.manage")]
    [InlineData("departments.manage")]
    [InlineData("audit.view")]
    [InlineData("jobs.view")]
    [InlineData("thresholds.manage")]
    [InlineData("feedback.summary.view")]
    public void Protected_tier_permissions_are_marked_Protected_at_every_scope_they_allow(string key)
    {
        All[key].TierByScope.Values.Should().OnlyContain(t => t == Tier.Protected);
    }

    [Fact]
    public void Import_users_allows_Department_as_well_as_Organisation()
    {
        // Ported from Cadence with one deliberate fix: Cadence's own catalog declares this
        // Organisation-only, but its real AnyHead gate and its actual seeded role_permissions data
        // both admit department heads at Department scope — a latent mismatch in Cadence itself
        // (dormant there only because that endpoint was never cut over to [RequiresPermission]),
        // caught by RoleCatalogSeedTests when porting the real seed data into Pulse.
        All["import.users"].AllowedScopes.Should().Contain(Scope.Department);
    }
}
