using System.Net;
using System.Text.Json;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xygnal.Application.Discovery;

namespace Xygnal.Infrastructure.Discovery;

/// <summary>
/// The conferences of the directory: today's list with <c>Directory:Refresh</c>, else the one that came with this version.
/// It is downloaded at most once a day, for all sources together: the first source that needs it reads it, and the others wait.
/// </summary>
public sealed class ConferenceList(OutboundHttp http, IOptions<DirectoryOptions> options, TimeProvider clock, ILogger<ConferenceList> log)
    : IDisposable
{
    internal const string Host = "raw.githubusercontent.com";

    private readonly SemaphoreSlim turn = new(1, 1);
    private IReadOnlyDictionary<string, Conference[]> list = StarterDirectory.Conferences;
    private DateTimeOffset checkAfter;

    /// <summary>Never fails: without an answer it is the last list that was read.</summary>
    internal async Task<IReadOnlyDictionary<string, Conference[]>> CurrentAsync(CancellationToken ct)
    {
        if (!options.Value.Refresh) return list;
        await turn.WaitAsync(ct);
        try
        {
            var now = clock.GetUtcNow();
            if (now >= checkAfter)
            {
                checkAfter = now.AddDays(1);
                await DownloadAsync(now, ct);
            }
            return list;
        }
        finally { turn.Release(); }
    }

    private async Task DownloadAsync(DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            var found = new Dictionary<string, Conference[]>();
            foreach (var topic in StarterDirectory.Topics.Keys)
                found[topic] = [.. await ReadAsync(topic, now.Year, ct), .. await ReadAsync(topic, now.Year + 1, ct)];
            // An empty answer to everything means that the list has moved.
            if (found.Values.Any(rows => rows.Length > 0)) list = found;
            else log.LogWarning("There is no list of conferences anymore. The last one stays");
        }
        catch (Exception e) when (e is OutboundException or JsonException)
        {
            log.LogWarning("The list of conferences couldn't be read ({Failure}). The last one stays", e.GetType().Name);
        }
    }

    public void Dispose() => turn.Dispose();

    private async Task<Conference[]> ReadAsync(string topic, int year, CancellationToken ct)
    {
        var answer = await http.SendAsync(new($"https://{Host}/tech-conferences/conference-data/main/conferences/{year}/{topic}.json")
        {
            Headers = [new("User-Agent", "Xygnal/1.0")], MayVisit = url => url.Host == Host
        }, ct);
        // Not every topic has events in every year.
        if (answer.Status == HttpStatusCode.NotFound) return [];
        if (!answer.IsSuccess) throw new OutboundException($"{Host} answered {(int)answer.Status}.", mayWorkLater: true);
        return JsonSerializer.Deserialize<Conference[]>(answer.Text, JsonSerializerOptions.Web) ?? [];
    }
}
