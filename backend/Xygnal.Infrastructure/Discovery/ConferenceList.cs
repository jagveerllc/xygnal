using System.Net;
using System.Text.Json;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xygnal.Application.Discovery;

namespace Xygnal.Infrastructure.Discovery;

/// <summary>
/// The conferences of the directory: today's list with <c>Directory:Refresh</c>, else the one that came with this version.
/// It is downloaded at most once a day, for all sources together. The worker asks for one source after the other.
/// </summary>
public sealed class ConferenceList(OutboundHttp http, IOptions<DirectoryOptions> options, TimeProvider clock, ILogger<ConferenceList> log)
{
    internal const string Host = "raw.githubusercontent.com";

    private IReadOnlyDictionary<string, Conference[]> list = StarterDirectory.Conferences;
    private DateTimeOffset checkAfter;

    /// <summary>Never fails: without an answer it is the last list that was read.</summary>
    internal async Task<IReadOnlyDictionary<string, Conference[]>> CurrentAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!options.Value.Refresh || now < checkAfter) return list;
        checkAfter = now.AddDays(1);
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
        return list;
    }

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
