using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.UnitTests.Access;

public class AccessScopeBuilderTests
{
    private static readonly Guid FlowEtl = Guid.NewGuid();
    private static readonly Guid FlowHr = Guid.NewGuid();

    private static readonly DeploymentInfo Daily = new(Guid.NewGuid(), "daily", FlowEtl, "etl", Set("gw:finance"));
    private static readonly DeploymentInfo Monthly = new(Guid.NewGuid(), "monthly", FlowEtl, "etl", Set("gw:finance", "critical"));
    private static readonly DeploymentInfo Internal = new(Guid.NewGuid(), "internal", FlowEtl, "etl", Set());
    private static readonly DeploymentInfo Payroll = new(Guid.NewGuid(), "payroll", FlowHr, "hr", Set("gw:hr"));
    private static readonly DeploymentInfo[] All = [Daily, Monthly, Internal, Payroll];

    private static IReadOnlySet<string> Set(params string[] values) => values.ToHashSet(StringComparer.Ordinal);

    private static GatewayUser User(string id, params string[] groups) => new(id, id, groups.ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static DeploymentGrant Grant(string principal, DeploymentAction actions, bool all = false,
        string[]? tags = null, string[]? names = null, Guid[]? ids = null) =>
        new([principal], new DeploymentSelector(all, Set(tags ?? []), Set(names ?? []), (ids ?? []).ToHashSet()), actions);

    [Fact]
    public void Tag_selector_grants_matching_deployments_and_their_flows()
    {
        var scope = AccessScopeBuilder.Build(User("alice", "finance"),
            [Grant("group:finance", DeploymentAction.View, tags: ["gw:finance"])], All);

        Assert.Equal(new[] { Daily.Id, Monthly.Id }.Order(), scope.ViewableDeployments.Order());
        Assert.Equal([FlowEtl], scope.ViewableFlows);
        Assert.Empty(scope.RunnableDeployments);
    }

    [Fact]
    public void Name_and_id_selectors_work()
    {
        var scope = AccessScopeBuilder.Build(User("alice"),
            [Grant("user:alice", DeploymentAction.View, names: ["hr/payroll"], ids: [Internal.Id])], All);

        Assert.Equal(new[] { Internal.Id, Payroll.Id }.Order(), scope.ViewableDeployments.Order());
        Assert.Equal(new[] { FlowEtl, FlowHr }.Order(), scope.ViewableFlows.Order());
    }

    [Fact]
    public void Tags_are_case_sensitive_like_prefect()
    {
        var scope = AccessScopeBuilder.Build(User("alice"),
            [Grant("user:alice", DeploymentAction.View, tags: ["GW:FINANCE"])], All);

        Assert.Empty(scope.ViewableDeployments);
    }

    [Fact]
    public void Actions_from_several_grants_are_combined_and_imply_view()
    {
        var scope = AccessScopeBuilder.Build(User("alice", "finance", "ops"),
        [
            Grant("group:finance", DeploymentAction.View, tags: ["gw:finance"]),
            Grant("group:ops", DeploymentAction.Run | DeploymentAction.Cancel, tags: ["critical"]),
            Grant("group:hr-ops", DeploymentAction.Run, tags: ["gw:hr"]), // ne s'applique pas
        ], All);

        Assert.Equal(new[] { Daily.Id, Monthly.Id }.Order(), scope.ViewableDeployments.Order());
        Assert.Equal([Monthly.Id], scope.RunnableDeployments);
        Assert.Equal([Monthly.Id], scope.CancellableDeployments);
        Assert.Empty(scope.StateChangeableDeployments);
    }

    [Fact]
    public void Change_state_is_granted_only_explicitly_and_implies_view()
    {
        var scope = AccessScopeBuilder.Build(User("alice", "admins"),
        [
            Grant("group:admins", DeploymentAction.Run | DeploymentAction.Cancel, tags: ["gw:finance"]),
            Grant("group:admins", DeploymentAction.ChangeState, names: ["hr/payroll"]),
        ], All);

        Assert.Equal([Payroll.Id], scope.StateChangeableDeployments);
        Assert.Contains(Payroll.Id, scope.ViewableDeployments);
        Assert.DoesNotContain(Payroll.Id, scope.RunnableDeployments);
    }

    [Fact]
    public void All_selector_covers_the_workspace()
    {
        var scope = AccessScopeBuilder.Build(User("bob", "support"), [Grant("group:support", DeploymentAction.View, all: true)], All);

        Assert.Equal(4, scope.ViewableDeployments.Count);
    }

    [Fact]
    public void User_without_matching_grant_gets_an_empty_scope()
    {
        var scope = AccessScopeBuilder.Build(User("eve", "guests"), [Grant("group:finance", DeploymentAction.View, all: true)], All);

        Assert.Same(AccessScope.Empty, scope);
    }

    [Theory]
    [InlineData("user:alice", true)]
    [InlineData("USER:ALICE", true)]
    [InlineData("group:Finance", true)]
    [InlineData("group:other", false)]
    [InlineData("user:", false)]
    [InlineData("alice", false)]
    [InlineData("role:admin", false)]
    public void Principal_matching(string principal, bool expected)
    {
        Assert.Equal(expected, DeploymentGrant.PrincipalMatches(principal, User("alice", "finance")));
    }
}
