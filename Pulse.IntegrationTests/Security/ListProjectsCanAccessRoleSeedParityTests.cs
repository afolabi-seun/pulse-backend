using Pulse.Application.Common;
using Pulse.Application.Common.Interfaces;
using Pulse.Application.Projects.Queries;
using Pulse.Domain.Engineers;
using Pulse.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.IntegrationTests.Security;

/// <summary>
/// Parity proof that the existing projects.view seed, already proven against GetProjectHandler by
/// ProjectsViewRoleSeedParityTests, ALSO matches ListProjectsHandler's per-row canAccess computation —
/// a genuinely different real method that happens to re-derive the same mechanism locally (for bulk
/// efficiency, rather than calling CanAccessProjectAsync per row). Unlike ProjectsListRoleSeedParityTests
/// (which only proves the flat reachability gate), this checks the CanAccess flag itself on an
/// own-realm project vs. a wholly unrelated one.
///
/// Only the 13 roles seeded for projects.list (ListProjectsHandler's own reachability gate) are
/// checked — Engineer/Designer can't reach this endpoint at all.
/// </summary>
[Collection("Integration")]
public class ListProjectsCanAccessRoleSeedParityTests : IntegrationTestBase, IClassFixture<PulseWebApplicationFactory>
{
    public ListProjectsCanAccessRoleSeedParityTests(PulseWebApplicationFactory factory) : base(factory) { }

    private static readonly string[] GlobalRoles =
        [Roles.ProductManager, Roles.ProjectManager, Roles.HeadOfPmo, Roles.HeadOfProduct];
    private static readonly string[] OrgReadOnlyRoles = [Roles.Executive, Roles.HR, Roles.Accountant];
    private static readonly string[] NonGlobalHeads =
        [Roles.HeadOfRnD, Roles.HeadOfDesign, Roles.HeadOfFunctional, Roles.HeadOfCoreBanking, Roles.HeadOfInfraDevOps];

    [Theory]
    [MemberData(nameof(OrganisationRoleData))]
    public async Task Organisation_and_org_read_only_roles_can_access_a_completely_unrelated_project(string role)
    {
        var (canAccessOwn, canAccessStranger) = await CanAccessAsync(role);

        canAccessOwn.Should().BeTrue($"role '{role}' should always access its own-realm project");
        canAccessStranger.Should().BeTrue($"role '{role}' is Organisation-equivalent for projects.view and should access any project");
    }

    public static IEnumerable<object[]> OrganisationRoleData() => GlobalRoles.Concat(OrgReadOnlyRoles).Select(r => new object[] { r });

    [Theory]
    [MemberData(nameof(RestrictedRoleData))]
    public async Task Team_and_department_scoped_roles_cannot_access_an_unrelated_project(string role)
    {
        var (canAccessOwn, canAccessStranger) = await CanAccessAsync(role);

        canAccessOwn.Should().BeTrue($"role '{role}' should always access its own realm's project");
        canAccessStranger.Should().BeFalse($"role '{role}' should not access a wholly unrelated project");
    }

    public static IEnumerable<object[]> RestrictedRoleData() => new[] { Roles.TeamLead }.Concat(NonGlobalHeads).Select(r => new object[] { r });

    /// <summary>Returns (CanAccess on an own-realm project, CanAccess on a wholly unrelated one).
    /// TeamLead's own realm is a project owned by its REAL led team; a non-global head's is a
    /// project owned by ANOTHER team in its own department; everyone else's is a project owned by
    /// their own team.</summary>
    private async Task<(bool CanAccessOwn, bool CanAccessStranger)> CanAccessAsync(string role)
    {
        using var scope = Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Engineer actor;
        Domain.Projects.Project ownRealmProject;
        if (role == Roles.TeamLead)
        {
            actor = await SeedEngineerAsync($"parity_list_{role}@pulse.io", role);
            var ledTeam = await SeedTeamAsync($"List Parity Led Team {role}", teamLeadId: actor.Id, department: "Actor Dept");
            await AssignEngineerToTeamAsync(actor.Id, ledTeam.Id);
            ownRealmProject = await SeedProjectAsync($"List Parity Own {role}", ownerTeamId: ledTeam.Id);
        }
        else if (NonGlobalHeads.Contains(role))
        {
            var actorTeam = await SeedTeamAsync($"List Parity Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_list_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            var ownDeptTeam = await SeedTeamAsync($"List Parity Own Dept Team {role}", department: "Actor Dept");
            ownRealmProject = await SeedProjectAsync($"List Parity Own {role}", ownerTeamId: ownDeptTeam.Id);
        }
        else
        {
            var actorTeam = await SeedTeamAsync($"List Parity Actor Team {role}", department: "Actor Dept");
            actor = await SeedEngineerAsync($"parity_list_{role}@pulse.io", role);
            await AssignEngineerToTeamAsync(actor.Id, actorTeam.Id);
            ownRealmProject = await SeedProjectAsync($"List Parity Own {role}", ownerTeamId: actorTeam.Id);
        }

        var strangerTeam = await SeedTeamAsync($"List Parity Stranger Team {role}", department: "Stranger Dept");
        var strangerProject = await SeedProjectAsync($"List Parity Stranger {role}", ownerTeamId: strangerTeam.Id);

        var handler = new ListProjectsHandler(
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IEngineerRepository>(),
            sp.GetRequiredService<ITeamRepository>(),
            sp.GetRequiredService<IProjectFollowRepository>(),
            sp.GetRequiredService<IRoleAccessResolver>());

        var result = await handler.Handle(new ListProjectsQuery(actor.Id, role), default);
        result.IsSuccess.Should().BeTrue();

        var byId = result.Data!.ToDictionary(p => p.Id, p => p.CanAccess);
        return (byId.GetValueOrDefault(ownRealmProject.Id), byId.GetValueOrDefault(strangerProject.Id));
    }
}
