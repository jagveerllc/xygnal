using System.Data;
using Microsoft.EntityFrameworkCore.Storage;
using Xygnal.Application.Abstractions;
using Xygnal.Application.Discovery;
using Xygnal.Domain.Discovery;

namespace Xygnal.Infrastructure;

public sealed partial class XygnalDbContext(DbContextOptions<XygnalDbContext> options) : DbContext(options), IXygnalDbContext
{
    public DbSet<Product> Products => Set<Product>();
    partial void ConfigureDiscovery(ModelBuilder model);
    partial void ConfigureActions(ModelBuilder model);
    partial void ConfigureGrowth(ModelBuilder model);
    partial void ConfigureIdentity(ModelBuilder model);
    partial void ConfigureAi(ModelBuilder model);
    partial void ConfigureReceipts(ModelBuilder model);

    protected override void OnModelCreating(ModelBuilder model)
    {
        var products = model.Entity<Product>();
        products.HasAlternateKey(p => new {p.WorkspaceId, p.Id});
        products.Property(p => p.Revision).IsConcurrencyToken();
        products.HasIndex(p => new {p.WorkspaceId, p.IsSample, p.Name}).IsUnique();
        ConfigureIdentity(model);
        ConfigureDiscovery(model);
        ConfigureActions(model);
        ConfigureGrowth(model);
        ConfigureAi(model);
        ConfigureReceipts(model);
        foreach (var type in model.Model.GetEntityTypes().Where(t => t.FindProperty("WorkspaceId")?.ClrType == typeof(Guid)).ToArray())
            model.Entity(type.ClrType).HasOne(typeof(Xygnal.Domain.Identity.Workspace)).WithMany()
                .HasForeignKey("WorkspaceId").OnDelete(DeleteBehavior.Cascade);
    }

    public async Task<IDbContextTransaction?> BeginWorkspaceWriteAsync(Guid workspaceId, CancellationToken ct)
    {
        if (!Database.IsRelational()) return null;
        var tx = Database.CurrentTransaction == null
            ? await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct) : null;
        try
        {
            if (Database.IsNpgsql())
                await Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Workspaces\" WHERE \"Id\" = {workspaceId} FOR NO KEY UPDATE", ct);
            return tx;
        }
        catch
        {
            if (tx != null) await tx.DisposeAsync();
            throw;
        }
    }

    // The same expressions as the GIN indexes on "Opportunities" and "Signals", or PostgreSQL wouldn't use them.
    public IQueryable<Opportunity> Matching(IQueryable<Opportunity> rows, string words) => Database.IsNpgsql()
        ? rows.Where(o => EF.Functions.ToTsVector("simple", o.Title + " " + o.Text)
            .Matches(EF.Functions.PlainToTsQuery("simple", words)))
        : rows.Where(o => (o.Title + " " + o.Text).ToLower().Contains(words.ToLower()));

    public IQueryable<SignalView> Matching(IQueryable<SignalView> rows, string words) => Database.IsNpgsql()
        ? rows.Where(s => EF.Functions.ToTsVector("simple", s.Title + " " + s.Text)
            .Matches(EF.Functions.PlainToTsQuery("simple", words)))
        : rows.Where(s => (s.Title + " " + s.Text).ToLower().Contains(words.ToLower()));
}
