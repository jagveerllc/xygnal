namespace Xygnal.Application.Actions;

/// <summary>Where an action happens. Every channel but manual can be a connected account.</summary>
public static class Channel
{
    public const string Manual = "manual";
    public const string Caxadia = "caxadia";
    public const string Resend = "resend";
    public const string Instagram = "instagram";
    public const string X = "x";
    public const string LinkedIn = "linkedin";
    public const string Reddit = "reddit";

    public static readonly string[] All = [Manual, Caxadia, Resend, Instagram, X, LinkedIn, Reddit];

    /// <summary>People connect these by signing in with the provider, not with a pasted key.</summary>
    public static bool HasSignIn(string channel) => channel is X or LinkedIn or Instagram;
}
