using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Xygnal.Application.Actions;

/// <summary>What an image's temporary public address stands for. Providers fetch the image while an action is being sent.</summary>
internal sealed record DeliveryImageToken(Guid WorkspaceId, Guid ActionId, Guid DeliveryId)
{
    private static IDataProtector Protector(IDataProtectionProvider protection) => protection.CreateProtector("xygnal.delivery.jpeg.v1");

    public string Url(IDataProtectionProvider protection, AppInstance app) =>
        $"{app.PublicUrl}/api/delivery/media/{Protector(protection).Protect($"{WorkspaceId:D}/{ActionId:D}/{DeliveryId:D}")}.jpg";

    public static DeliveryImageToken? Read(IDataProtectionProvider protection, string token)
    {
        try
        {
            var ids = Protector(protection).Unprotect(token).Split('/').Select(Guid.Parse).ToArray();
            return new(ids[0], ids[1], ids[2]);
        }
        catch (CryptographicException) { return null; }
    }
}
