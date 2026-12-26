using Jagveer.Platform.Runtime.OutsideAccounts;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Xygnal.Domain.Actions;
using AiRequest = Xygnal.Domain.Ai.AiRequest;
using Xygnal.Domain.Discovery;
using Xygnal.Domain.Growth;
using Xygnal.Domain.Identity;

namespace Xygnal.Application.Abstractions;

/// <summary>
/// What handlers see of the database. They query EF Core through it directly, without repositories, because the rules
/// about who may read what are composed query filters.
/// </summary>
public interface IXygnalDbContext
{
    DbSet<Product> Products { get; }

    DbSet<Source> Sources { get; }
    DbSet<Signal> Signals { get; }
    DbSet<SignalRevision> SignalRevisions { get; }
    DbSet<Opportunity> Opportunities { get; }
    DbSet<ReviewEvent> Reviews { get; }
    DbSet<SavedView> Views { get; }

    DbSet<WorkItem> WorkItems { get; }
    DbSet<WorkChange> WorkChanges { get; }
    DbSet<ActionMedia> ActionMedia { get; }
    DbSet<ChannelGrant> ChannelGrants { get; }
    DbSet<OutsideAccount> OutsideAccounts { get; }
    DbSet<Delivery> Deliveries { get; }
    DbSet<DeliveryEvent> DeliveryEvents { get; }
    DbSet<MessageCounter> MessageCounters { get; }

    DbSet<Campaign> Campaigns { get; }
    DbSet<CampaignLink> CampaignLinks { get; }
    DbSet<Contact> Contacts { get; }
    DbSet<JourneyEntry> JourneyEntries { get; }
    DbSet<EmailSuppression> EmailSuppressions { get; }
    DbSet<ManualOutcome> ManualOutcomes { get; }
    DbSet<ProductEvent> ProductEvents { get; }
    DbSet<EventKey> EventKeys { get; }
    DbSet<EventUsage> EventUsage { get; }

    DbSet<AiRequest> AiRequests { get; }

    DbSet<Account> Accounts { get; }
    DbSet<Workspace> Workspaces { get; }
    DbSet<Membership> Memberships { get; }
    DbSet<CalendarLink> CalendarLinks { get; }

    DatabaseFacade Database { get; }
    ChangeTracker ChangeTracker { get; }
    EntityEntry<T> Entry<T>(T entity) where T : class;
    EntityEntry<T> Attach<T>(T entity) where T : class;
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Holds the workspace's row until the transaction ends, so that its imports, limits and consent changes take turns
    /// while other workspaces go on. Returns the transaction to commit, or null inside one (which then holds the row) and
    /// without a relational database.
    /// </summary>
    Task<IDbContextTransaction?> BeginWorkspaceWriteAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>Keeps an event key from being replaced or revoked until the transaction ends.</summary>
    Task HoldEventKeyAsync(Guid keyId, CancellationToken ct);

    /// <summary>The opportunities whose title or text has every word of <paramref name="words"/>.</summary>
    IQueryable<Opportunity> Matching(IQueryable<Opportunity> rows, string words);

    /// <inheritdoc cref="Matching(IQueryable{Opportunity}, string)"/>
    IQueryable<Xygnal.Application.Discovery.SignalView> Matching(IQueryable<Xygnal.Application.Discovery.SignalView> rows, string words);
}
