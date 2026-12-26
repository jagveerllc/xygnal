namespace Xygnal.Application.Actions;

/// <summary>Who is connecting an account by signing in, and for what. The browser that started keeps it, encrypted.</summary>
public sealed record ProviderLogin(Guid WorkspaceId, Guid UserId, StartLogin Target)
{
    /// <summary>Where the provider sends the browser back. It is registered there.</summary>
    public static string Callback(AppInstance app, string channel) => $"{app.PublicUrl}/api/delivery/oauth/{channel}";
}
