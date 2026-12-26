using Jagveer.Platform.Runtime.OutsideAccounts;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;

namespace Xygnal.Infrastructure;

public sealed partial class XygnalDbContext
{
    public DbSet<WorkItem> WorkItems => Set<WorkItem>();
    public DbSet<WorkChange> WorkChanges => Set<WorkChange>();
    public DbSet<ActionMedia> ActionMedia => Set<ActionMedia>();
    public DbSet<ChannelGrant> ChannelGrants => Set<ChannelGrant>();
    public DbSet<OutsideAccount> OutsideAccounts => Set<OutsideAccount>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<DeliveryEvent> DeliveryEvents => Set<DeliveryEvent>();
    public DbSet<MessageCounter> MessageCounters => Set<MessageCounter>();

    partial void ConfigureActions(ModelBuilder model)
    {
        var w = model.Entity<WorkItem>();
        w.HasAlternateKey(a => new { a.WorkspaceId, a.Id });
        w.HasAlternateKey(a => new { a.WorkspaceId, a.ProductId, a.Id });
        w.HasIndex(a => new { a.WorkspaceId, a.ProductId, a.OpenKey }).IsUnique();
        w.HasIndex(a => new { a.WorkspaceId, a.UpdatedAt });
        w.HasIndex(a => new { a.Status, a.UpdatedAt });
        w.HasIndex(a => new { a.ConnectionId, a.Receipt });
        w.Property(a => a.Revision).IsConcurrencyToken();
        w.Property(a => a.Cost).HasPrecision(14, 2);
        w.HasOne<Product>().WithMany().HasForeignKey(a => new { a.WorkspaceId, a.ProductId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.Id }).OnDelete(DeleteBehavior.Cascade);
        w.HasOne<Opportunity>().WithMany().HasForeignKey(a => new { a.WorkspaceId, a.ProductId, a.OpportunityId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.ProductId, p.Id }).OnDelete(DeleteBehavior.NoAction);
        w.HasOne<Campaign>().WithMany().HasForeignKey(a => new { a.WorkspaceId, a.ProductId, a.CampaignId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.ProductId, p.Id }).OnDelete(DeleteBehavior.NoAction);
        w.HasOne<Contact>().WithMany().HasForeignKey(a => new { a.WorkspaceId, a.ProductId, a.ContactId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.ProductId, p.Id }).OnDelete(DeleteBehavior.NoAction);
        w.HasOne<ChannelGrant>().WithMany().HasForeignKey(a => new { a.WorkspaceId, a.ProductId, a.ConnectionId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.ProductId, p.Id }).OnDelete(DeleteBehavior.NoAction);

        var c = model.Entity<ChannelGrant>();
        c.HasAlternateKey(a => new { a.WorkspaceId, a.Id });
        c.HasAlternateKey(a => new { a.WorkspaceId, a.ProductId, a.Id });
        c.Property(a => a.RevokedAt).IsConcurrencyToken();
        c.HasOne<Product>().WithMany().HasForeignKey(a => new { a.WorkspaceId, a.ProductId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.Id }).OnDelete(DeleteBehavior.Cascade);

        model.AddOutsideAccountTable();
        model.Entity<OutsideAccount>().HasOne<ChannelGrant>().WithMany().HasForeignKey(a => a.OwnerId).OnDelete(DeleteBehavior.Cascade);

        var history = model.Entity<WorkChange>();
        history.HasKey(h => new { h.WorkspaceId, h.WorkItemId, h.Revision });
        history.HasOne<WorkItem>().WithMany().HasForeignKey(a => new { a.WorkspaceId, a.WorkItemId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.Id }).OnDelete(DeleteBehavior.Cascade);

        var media = model.Entity<ActionMedia>();
        media.HasKey(m => new { m.WorkspaceId, m.WorkItemId });
        media.HasOne<WorkItem>().WithOne().HasForeignKey<ActionMedia>(a => new { a.WorkspaceId, a.WorkItemId })
            .HasPrincipalKey<WorkItem>(a => new { a.WorkspaceId, a.Id }).OnDelete(DeleteBehavior.Cascade);
        var deliveries = model.Entity<Delivery>();
        deliveries.HasIndex(d => new { d.WorkspaceId, d.WorkItemId }).IsUnique();
        deliveries.HasOne<WorkItem>().WithOne().HasForeignKey<Delivery>(a => new { a.WorkspaceId, a.WorkItemId })
            .HasPrincipalKey<WorkItem>(a => new { a.WorkspaceId, a.Id }).OnDelete(DeleteBehavior.Cascade);
        var events = model.Entity<DeliveryEvent>();
        events.HasKey(e => new { e.WorkspaceId, e.ConnectionId, e.MessageId });
        events.HasOne<ChannelGrant>().WithMany().HasForeignKey(e => new { e.WorkspaceId, e.ConnectionId })
            .HasPrincipalKey(g => new { g.WorkspaceId, g.Id }).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MessageCounter>().HasKey(s => new { s.WorkspaceId, s.Month });
        model.Entity<MessageCounter>().Property(s => s.Count).IsConcurrencyToken();
    }
}
