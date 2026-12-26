using Jagveer.Platform.Runtime.OutsideAccounts;

namespace Xygnal.Application.Actions;

public static class OutsideAccountRemoval
{
    /// <summary>
    /// Forgets accounts and gives their tokens back. Call it before what they belong to is deleted: the database deletes the
    /// rows with it, and then nobody tells the provider.
    /// </summary>
    public static async Task RemoveAsync(this IOutsideAccounts accounts, IQueryable<OutsideAccount> which, CancellationToken ct)
    {
        foreach (var id in await which.Select(a => a.Id).ToListAsync(ct)) await accounts.RemoveAsync(id, ct);
    }
}
