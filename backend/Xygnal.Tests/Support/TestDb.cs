using Jagveer.Platform.Runtime.Workspaces;

namespace Xygnal.Tests;

public static class TestDb
{
    public static Task<PostgresFixture> PostgresAsync() => PostgresFixture.CreateAsync();
    public static XygnalDbContext Create() => new(new DbContextOptionsBuilder<XygnalDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    /// <summary>The owner of a workspace whose plan has everything.</summary>
    public static Actor Owner() => new()
    {
        WorkspaceId = Guid.NewGuid(), UserId = Guid.NewGuid(), Subject = "test-user", Role = "Owner", Slug = "personal",
        ExternalId = "ws_personal",
        Plan = new("pro", new HashSet<string> { "agents", "ai" }, new Dictionary<string, int?>
        {
            ["products"] = null, ["sources"] = null, ["contacts"] = null, ["messages"] = null, ["events"] = null, ["source_interval_hours"] = 1
        })
    };

    /// <summary>Changes one limit of the actor's plan. Null is unlimited.</summary>
    public static void SetLimit(this Actor actor, string limit, int? max) =>
        actor.Plan = new(actor.Plan.Tier, actor.Plan.Features, new Dictionary<string, int?>(actor.Plan.Limits) { [limit] = max });

    public static void SetFeatures(this Actor actor, params string[] features) =>
        actor.Plan = new WorkspaceEntitlements(actor.Plan.Tier, features.ToHashSet(), actor.Plan.Limits);
}
