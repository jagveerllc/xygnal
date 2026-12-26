namespace Xygnal.Application.Discovery;

/// <summary>Reads one public web page for the person who named it.</summary>
public interface IPageReader
{
    /// <returns>Null when there is no page that can be read.</returns>
    Task<WebPage?> ReadAsync(string url, CancellationToken ct);
}

/// <summary>What a web page says, as plain text.</summary>
public sealed record WebPage(string Title, string Description, string Text);
