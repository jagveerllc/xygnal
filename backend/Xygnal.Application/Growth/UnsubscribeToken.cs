using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Xygnal.Domain.Growth;

namespace Xygnal.Application.Growth;

/// <summary>
/// Whom an unsubscribe link belongs to. It is bound to the address that the email went to: an old link must never opt
/// out a corrected address, and must still work after the contact has been erased.
/// </summary>
internal sealed record UnsubscribeToken(Guid WorkspaceId, Guid ProductId, string AddressKey)
{
    private static IDataProtector Protector(IDataProtectionProvider protection) =>
        protection.CreateProtector("Xygnal.Unsubscribe.v1");

    public static string Create(IDataProtectionProvider protection, Contact contact) => Protector(protection)
        .Protect(JsonSerializer.Serialize(new UnsubscribeToken(contact.WorkspaceId, contact.ProductId, contact.AddressKey)));

    public static UnsubscribeToken? Read(IDataProtectionProvider protection, string token)
    {
        try { return JsonSerializer.Deserialize<UnsubscribeToken>(Protector(protection).Unprotect(token)); }
        catch (Exception e) when (e is CryptographicException or JsonException) { return null; }
    }
}
