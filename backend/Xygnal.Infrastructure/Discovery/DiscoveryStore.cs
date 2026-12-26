using Xygnal.Domain.Discovery;

namespace Xygnal.Infrastructure;

public sealed partial class XygnalDbContext
{
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<Signal> Signals => Set<Signal>();
    public DbSet<Opportunity> Opportunities => Set<Opportunity>();
    public DbSet<SavedView> Views => Set<SavedView>();
    public DbSet<ReviewEvent> Reviews => Set<ReviewEvent>();
    public DbSet<SignalRevision> SignalRevisions => Set<SignalRevision>();

    partial void ConfigureDiscovery(ModelBuilder model)
    {
        var source = model.Entity<Source>();
        source.Property(x => x.Revision).IsConcurrencyToken();
        source.HasAlternateKey(x => new { x.WorkspaceId, x.ProductId, x.Id });
        source.HasIndex(x => new { x.WorkspaceId, x.ProductId, x.Key }).IsUnique();
        source.HasIndex(x => new { x.NextRunAt, x.LeaseUntil });
        source.HasIndex(x => x.ExpiresAt);
        source.HasOne<Product>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProductId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Cascade);

        var signal = model.Entity<Signal>();
        signal.Property(x => x.Revision).IsConcurrencyToken();
        signal.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        signal.HasIndex(x => new { x.WorkspaceId, x.SourceId, x.Key }).IsUnique();
        signal.HasIndex(x => new { x.WorkspaceId, x.ObservedAt });
        signal.HasOne<Source>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProductId, x.SourceId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ProductId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        signal.HasOne<Opportunity>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProductId, x.OpportunityId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.ProductId, x.Id }).OnDelete(DeleteBehavior.Cascade);

        var revision = model.Entity<SignalRevision>();
        revision.HasKey(x => new { x.WorkspaceId, x.SignalId, x.Revision });
        revision.HasOne<Signal>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.SignalId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Cascade);

        var opp = model.Entity<Opportunity>();
        opp.Property(x => x.Revision).IsConcurrencyToken();
        opp.HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        opp.HasAlternateKey(x => new { x.WorkspaceId, x.ProductId, x.Id });
        opp.HasIndex(x => new { x.WorkspaceId, x.ProductId, x.Key }).IsUnique();
        opp.HasIndex(x => new { x.WorkspaceId, x.Status, x.Score });
        opp.HasIndex(x => new { x.WorkspaceId, x.ProductId, x.UpdatedAt }).HasFilter("\"Unjudged\"");
        opp.HasIndex(x => new { x.WorkspaceId, x.JudgedAt });
        opp.HasOne<Product>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProductId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        if (Database.IsNpgsql())
        {
            opp.HasIndex(x => new { x.Title, x.Text }).HasMethod("GIN").IsTsVectorExpressionIndex("simple");
            signal.HasIndex(x => new { x.Title, x.Text }).HasMethod("GIN").IsTsVectorExpressionIndex("simple");
        }

        var review = model.Entity<ReviewEvent>();
        review.HasOne<Opportunity>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.OpportunityId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        review.HasIndex(x => new { x.WorkspaceId, x.OpportunityId, x.At });
        var view = model.Entity<SavedView>();
        view.HasIndex(x => new { x.WorkspaceId, x.UserId });
        view.HasOne<Product>().WithMany().HasForeignKey(x => new { x.WorkspaceId, x.ProductId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Cascade);
    }
}
