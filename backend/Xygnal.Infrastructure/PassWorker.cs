using Jagveer.Platform.Runtime.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Xygnal.Infrastructure;

/// <summary>Background work that takes one small piece at a time and is safe to run twice.</summary>
public interface IPass
{
    /// <summary>Does the next piece. False: there is nothing to do now.</summary>
    Task<bool> RunOnceAsync(CancellationToken ct);
}

/// <summary>Runs <typeparamref name="TPass"/> piece after piece, <paramref name="atOnce"/> at a time, each with services of its own.</summary>
public sealed class PassWorker<TPass>(IServiceScopeFactory scopes, TimeProvider clock, ILogger<TPass> log, string step, TimeSpan idle, int atOnce)
    : BackgroundService where TPass : class, IPass
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, atOnce).Select(_ => RunAsync(stoppingToken)));

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var tries = new FailedTries(clock, log);
        while (!stoppingToken.IsCancellationRequested)
        {
            var busy = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                busy = await scope.ServiceProvider.GetRequiredService<TPass>().RunOnceAsync(stoppingToken);
                tries.Worked(step);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            // Another worker or a person was first. The next piece may be waiting.
            catch (DbUpdateConcurrencyException) { busy = true; }
            catch (Exception e) { tries.Failed(step, e); }
            await Task.Delay(busy ? TimeSpan.FromSeconds(1) : idle, stoppingToken);
        }
    }
}

public static class PassWorkerExtensions
{
    /// <param name="step">What it does, for the log: "Couldn't …".</param>
    /// <param name="idle">How long to wait when there is nothing to do.</param>
    /// <param name="atOnce">How many pieces run side by side, for work that waits for others.</param>
    public static IServiceCollection AddPass<TPass>(this IServiceCollection services, string step, TimeSpan idle, int atOnce = 1)
        where TPass : class, IPass =>
        services.AddScoped<TPass>().AddSingleton<IHostedService>(provider =>
            ActivatorUtilities.CreateInstance<PassWorker<TPass>>(provider, step, idle, atOnce));
}
