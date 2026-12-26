using FluentValidation;
using Jagveer.Platform.Runtime;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xygnal.Application.Abstractions;
using Xygnal.Application.Actions;
using Xygnal.Application.Discovery;
using Xygnal.Application.Growth;
using Xygnal.Application.Ai;
using Xygnal.Application.Research;
using Xygnal.Application.Workspaces;
using Xygnal.Infrastructure.Actions;
using Xygnal.Infrastructure.Discovery;
using Xygnal.Infrastructure.Research;

namespace Xygnal.Tests;

/// <summary>
/// Sends requests through the same pipeline as HTTP and MCP (validators included), over one DbContext.
/// </summary>
public sealed class XygnalHandlers : IDisposable
{
    private readonly ServiceProvider services;
    private readonly IServiceScope scope;

    /// <param name="db">Shared with the test, which may look at tracked rows.</param>
    /// <param name="authority">Answers who a stored user is now. Nobody has access when null.</param>
    /// <param name="clock">The system clock when null.</param>
    /// <param name="configure">Changes to the services, such as other options.</param>
    /// <param name="settings">Settings besides those that every deployment has.</param>
    public XygnalHandlers(XygnalDbContext db, IAuthority? authority = null, TimeProvider? clock = null,
        Action<IServiceCollection>? configure = null, Dictionary<string, string?>? settings = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(TestAccounts.Settings)
            .AddInMemoryCollection([new("App:SigningSecret", "for-tests-only-never-for-production")]).AddInMemoryCollection(settings).Build();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddSingleton(clock ?? TimeProvider.System);
        collection.AddXygnalApplication();
        collection.AddAccounts<XygnalDbContext>(config, "xygnal");
        collection.AddPurchases(config, AskResearchCommandHandler.IsPart);
        collection.AddOutbound(config);
        collection.AddChannels<XygnalDbContext>();
        collection.AddSingleton(db);
        collection.AddSingleton<IXygnalDbContext>(db);
        collection.AddSingleton(authority ?? new TestAuthority(null));
        collection.AddAppSecret(config);
        collection.AddSingleton(Options.Create(new DeliveryOptions()));
        collection.AddSingleton(Options.Create(new GrowthOptions()));
        collection.AddXygnalDelivery();
        collection.AddXygnalAi(config);
        collection.AddSingleton<IUsageMeter, FakeUsage>();
        collection.AddSingleton(Options.Create(new DirectoryOptions()));
        collection.AddSingleton<ConferenceList>();
        configure?.Invoke(collection);
        services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        scope = services.CreateScope();
    }

    public Task<T> Send<T>(IRequest<T> request) => scope.ServiceProvider.GetRequiredService<ISender>().Send(request);

    public Task Send(IRequest request) => scope.ServiceProvider.GetRequiredService<ISender>().Send(request);

    /// <summary>Every item of a list, page by page.</summary>
    public async Task<List<T>> SendAll<T>(Func<string?, IRequest<ListPage<T>>> page)
    {
        var (items, cursor) = (new List<T>(), (string?)null);
        do
        {
            var next = await Send(page(cursor));
            items.AddRange(next.Items);
            cursor = next.NextCursor;
        }
        while (cursor != null);
        return items;
    }

    public T Service<T>() where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>A class built from the handlers' services, such as a worker.</summary>
    public T Create<T>(params object[] parameters) => ActivatorUtilities.CreateInstance<T>(scope.ServiceProvider, parameters);

    /// <summary>The status that the API answers when it refuses <paramref name="operation"/>.</summary>
    public static async Task<int> RefusedAsync(Func<Task> operation) => await Record.ExceptionAsync(operation) switch
    {
        ProblemException problem => problem.Status,
        ValidationException => 400,
        null => throw new Xunit.Sdk.XunitException("The operation was allowed."),
        var other => throw new Xunit.Sdk.XunitException("Not a refusal: " + other)
    };

    public Task<int> Refused<T>(IRequest<T> request) => RefusedAsync(() => Send(request));

    public Task<int> Refused(IRequest request) => RefusedAsync(() => Send(request));

    public void Dispose()
    {
        scope.Dispose();
        services.Dispose();
    }
}

/// <summary>Everyone is <paramref name="actor"/>, unless <paramref name="onResolve"/> throws or changes the actor first.</summary>
public sealed class TestAuthority(Actor? actor, Action? onResolve = null) : IAuthority
{
    /// <summary>The people about whom Accounts doesn't answer.</summary>
    public HashSet<Guid> Unknown { get; } = [];

    public Task<Actor?> ResolveAsync(Guid workspaceId, Guid userId, CancellationToken ct)
    {
        onResolve?.Invoke();
        if (Unknown.Contains(userId)) throw new AccountsUnavailableException();
        return Task.FromResult(actor);
    }
}

/// <summary>The usage that Accounts keeps, in memory. <see cref="Settled"/> lists what each meter was charged.</summary>
public sealed class FakeUsage : IUsageMeter
{
    /// <summary>The workspace has nothing left.</summary>
    public bool Empty { get; set; }

    public Dictionary<string, decimal> Reserved { get; } = [];
    public List<string> Settled { get; } = [];

    public Task<UsageHold> ReserveAsync(string workspaceId, string accountSub, string meter, decimal quantity, string operation, CancellationToken ct)
    {
        if (Empty) throw new UsageLimitException();
        Reserved[meter] = quantity;
        return Task.FromResult(new UsageHold(this, meter, DateTimeOffset.MaxValue));
    }

    public Task<bool> CommitAsync(string holdId, decimal quantity)
    {
        Settled.Add($"{holdId} {quantity:0}");
        return Task.FromResult(true);
    }

    public Task ReleaseAsync(string holdId)
    {
        Settled.Add($"{holdId} released");
        return Task.CompletedTask;
    }

    public Task<DateTimeOffset?> ExtendAsync(string holdId, int minutes, CancellationToken ct) => Task.FromResult<DateTimeOffset?>(DateTimeOffset.MaxValue);
}

public sealed class FakeClock : TimeProvider
{
    public DateTimeOffset Value { get; set; } = DateTimeOffset.Parse("2026-12-19T00:00:00Z");

    public override DateTimeOffset GetUtcNow() => Value;
}
