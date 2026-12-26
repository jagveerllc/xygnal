namespace Xygnal.Application.Common;

/// <summary>Web addresses that people and sources supply. Only public names: no credentials, ports or IP addresses.</summary>
public static class WebAddress
{
    private static readonly string[] Private = [".internal", ".local", ".localhost"];

    /// <summary>The address when it is one people could open, or null.</summary>
    public static Uri? Parse(string? value, bool https = false)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 2048 || text.Contains('\\') || text.Any(char.IsControl) ||
            !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "https" && (https || uri.Scheme != "http") ||
            uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.') || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
            return null;
        var host = uri.Host.TrimEnd('.');
        return Private.Any(suffix => host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) ? null : uri;
    }

    /// <summary>The normalized link, null when empty, or a 400.</summary>
    public static string? Link(string? value) => string.IsNullOrWhiteSpace(value) ? null
        : Parse(value)?.AbsoluteUri ?? throw new RuleException(400, "Enter a public HTTP or HTTPS link without credentials.");

    public static bool IsHttps(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>An address that Xygnal may fetch, or null.</summary>
    public static Uri? Fetchable(string? value) =>
        Parse(value, https: true) is { Fragment.Length: 0 } uri ? uri : null;
}
