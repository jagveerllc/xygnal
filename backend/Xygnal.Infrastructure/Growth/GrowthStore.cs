using Microsoft.EntityFrameworkCore.Storage;
using Xygnal.Domain.Actions;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;

namespace Xygnal.Infrastructure;

public sealed partial class XygnalDbContext
{
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<JourneyEntry> JourneyEntries => Set<JourneyEntry>();
    public DbSet<EmailSuppression> EmailSuppressions => Set<EmailSuppression>();
    public DbSet<CampaignLink> CampaignLinks => Set<CampaignLink>();
    public DbSet<ManualOutcome> ManualOutcomes => Set<ManualOutcome>();
    public DbSet<ProductEvent> ProductEvents => Set<ProductEvent>();
    public DbSet<EventKey> EventKeys => Set<EventKey>();
    public DbSet<EventUsage> EventUsage => Set<EventUsage>();

    public async Task HoldEventKeyAsync(Guid keyId, CancellationToken ct)
    {
        if (Database.IsNpgsql())
            await Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"EventKeys\" WHERE \"Id\"={keyId} FOR SHARE", ct);
    }

    partial void ConfigureGrowth(ModelBuilder model)
    {
        foreach (var entity in new[] { typeof(Campaign), typeof(Contact), typeof(CampaignLink),
                     typeof(ProductEvent), typeof(EventKey) })
        {
            model.Entity(entity).HasOne(typeof(Product)).WithMany()
                .HasForeignKey("WorkspaceId", "ProductId").HasPrincipalKey("WorkspaceId", "Id")
                .OnDelete(DeleteBehavior.Cascade);
        }
        foreach (var entity in new[] { typeof(Campaign), typeof(Contact), typeof(CampaignLink) })
            model.Entity(entity).HasAlternateKey("WorkspaceId", "ProductId", "Id");

        model.Entity<Campaign>().Property(c => c.Revision).IsConcurrencyToken();
        var contact = model.Entity<Contact>();
        contact.HasIndex(c => new { c.WorkspaceId, c.ProductId, c.AddressKey }).IsUnique();
        contact.HasIndex(c => c.OptOutToken).IsUnique();
        contact.Property(c => c.Revision).IsConcurrencyToken();
        contact.HasOne<Opportunity>().WithMany().HasForeignKey(c => new { c.WorkspaceId, c.ProductId, c.OpportunityId })
            .HasPrincipalKey(o => new { o.WorkspaceId, o.ProductId, o.Id }).OnDelete(DeleteBehavior.NoAction);
        // Only the workspace takes an opt-out along. It counts after its product is deleted.
        var optOut = model.Entity<EmailSuppression>();
        optOut.HasKey(c => new { c.WorkspaceId, c.ProductId, c.AddressKey });
        // For what was kept before the time was.
        optOut.Property(c => c.At).HasDefaultValueSql("now()");
        model.Entity<JourneyEntry>().HasOne<Contact>().WithMany()
            .HasForeignKey(c => new { c.WorkspaceId, c.ProductId, c.ContactId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.ProductId, c.Id }).OnDelete(DeleteBehavior.Cascade);

        var links = model.Entity<CampaignLink>();
        links.HasIndex(l => l.Reference).IsUnique();
        links.HasOne<Campaign>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.ProductId, l.CampaignId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.ProductId, c.Id }).OnDelete(DeleteBehavior.Cascade);
        links.HasOne<WorkItem>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.ProductId, l.ActionId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.ProductId, a.Id }).OnDelete(DeleteBehavior.Cascade);

        var outcomes = model.Entity<ManualOutcome>();
        outcomes.HasKey(o => new { o.WorkspaceId, o.IdempotencyKey });
        outcomes.Property(o => o.ReplacedAt).IsConcurrencyToken();
        outcomes.HasOne<WorkItem>().WithMany().HasForeignKey(o => new { o.WorkspaceId, o.ProductId, o.ActionId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.ProductId, a.Id }).OnDelete(DeleteBehavior.Cascade);

        var keys = model.Entity<EventKey>();
        keys.HasIndex(k => new { k.WorkspaceId, k.ProductId }).IsUnique();
        keys.Property(k => k.Revision).IsConcurrencyToken();
        var events = model.Entity<ProductEvent>();
        events.HasKey(e => new { e.WorkspaceId, e.ProductId, e.EventId });
        events.Property(e => e.Revision).IsConcurrencyToken();
        events.HasIndex(e => new { e.WorkspaceId, e.ProductId, e.OccurredAt });
        events.HasOne<CampaignLink>().WithMany().HasForeignKey(e => new { e.WorkspaceId, e.ProductId, e.FirstLinkId })
            .HasPrincipalKey(l => new { l.WorkspaceId, l.ProductId, l.Id }).OnDelete(DeleteBehavior.Cascade);
        events.HasOne<CampaignLink>().WithMany().HasForeignKey(e => new { e.WorkspaceId, e.ProductId, e.LastLinkId })
            .HasPrincipalKey(l => new { l.WorkspaceId, l.ProductId, l.Id }).OnDelete(DeleteBehavior.Cascade);
        var usage = model.Entity<EventUsage>();
        usage.HasKey(u => new { u.WorkspaceId, u.Month });
        usage.HasOne<Workspace>().WithMany().HasForeignKey(u => u.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        usage.Property(u => u.Used).IsConcurrencyToken();
    }
}
