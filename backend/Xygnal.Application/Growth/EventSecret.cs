using Microsoft.AspNetCore.DataProtection;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>The secret that signs a product's events, stored encrypted for that product and key alone.</summary>
internal static class EventSecret
{
    private static IDataProtector Protector(IDataProtectionProvider protection, EventKey key) => protection
        .CreateProtector("Xygnal.Milestone.v1", key.WorkspaceId.ToString(), key.ProductId.ToString(), key.Id.ToString());

    public static string Protect(IDataProtectionProvider protection, EventKey key, string secret) =>
        Protector(protection, key).Protect(secret);

    public static string Read(IDataProtectionProvider protection, EventKey key) =>
        Protector(protection, key).Unprotect(key.ProtectedSecret);
}
