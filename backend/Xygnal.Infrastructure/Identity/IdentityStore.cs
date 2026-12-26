using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Microsoft.EntityFrameworkCore.Storage;
using Xygnal.Domain.Identity;

namespace Xygnal.Infrastructure;

public sealed partial class XygnalDbContext
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<CalendarLink> CalendarLinks => Set<CalendarLink>();

    partial void ConfigureIdentity(ModelBuilder model)
    {
        model.AddAccountTables();
        model.Entity<Account>().HasIndex(a => a.Sub).IsUnique();
        model.Entity<Workspace>().HasIndex(w => w.ExternalId).IsUnique();

        model.AddChannelTables();
        model.Entity<Channel>().HasOne<Workspace>().WithOne().HasForeignKey<Channel>(c => c.OwnerId).OnDelete(DeleteBehavior.Cascade);

        var members = model.Entity<Membership>();
        members.HasKey(m => new { m.WorkspaceId, m.UserId });
        members.HasOne<Account>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);

        var calendars = model.Entity<CalendarLink>();
        calendars.HasKey(l => new { l.WorkspaceId, l.UserId });
        calendars.HasIndex(l => l.Hash).IsUnique();
        calendars.HasOne<Membership>().WithMany().HasForeignKey(l => new { l.WorkspaceId, l.UserId }).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>
    /// Storing what Accounts says about people and workspaces, and deleting them, take turns. A row lock can't order them,
    /// because the row may not exist yet. Hold it only for local writes, never during a call to Accounts.
    /// </summary>
    internal async Task<IDbContextTransaction> BeginIdentityWriteAsync(CancellationToken ct)
    {
        var tx = await Database.BeginTransactionAsync(ct);
        try
        {
            await Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('xygnal-identity', 0))", ct);
            return tx;
        }
        catch
        {
            await tx.DisposeAsync();
            throw;
        }
    }
}
