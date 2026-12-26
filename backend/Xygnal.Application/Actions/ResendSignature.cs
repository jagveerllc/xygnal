using System.Security.Cryptography;
using System.Text;

namespace Xygnal.Application.Actions;

/// <summary>The signature of Resend's webhooks (the Standard Webhooks scheme).</summary>
internal static class ResendSignature
{
    public static bool IsSecret(string key)
    {
        if (!key.StartsWith("whsec_", StringComparison.Ordinal)) return false;
        try { return Convert.FromBase64String(key[6..]).Length >= 16; }
        catch (FormatException) { return false; }
    }

    public static bool IsValid(string key, DateTimeOffset now, string messageId, string timestamp, string signature, byte[] body)
    {
        if (signature.Length is 0 or > 2048 || timestamp.Length is 0 or > 20) return false;
        var entries = signature.Split(' ', 11, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length is 0 or > 10) return false;
        if (!IsSecret(key) || messageId.Length is 0 or > 160 || !long.TryParse(timestamp, out var seconds) ||
            seconds < now.ToUnixTimeSeconds() - 300 || seconds > now.ToUnixTimeSeconds() + 300) return false;
        var prefix = Encoding.UTF8.GetBytes($"{messageId}.{timestamp}.");
        var expected = HMACSHA256.HashData(Convert.FromBase64String(key[6..]), (byte[])[.. prefix, .. body]);
        Span<byte> hash = stackalloc byte[32];
        foreach (var entry in entries)
            if (entry.StartsWith("v1,", StringComparison.Ordinal) && Convert.TryFromBase64String(entry[3..], hash, out var n)
                && n == hash.Length && CryptographicOperations.FixedTimeEquals(expected, hash)) return true;
        return false;
    }
}
