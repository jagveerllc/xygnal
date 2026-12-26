namespace Xygnal.Infrastructure;

public sealed class WriteReceipt
{
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }
    public Guid Key { get; set; }
    public required string Fingerprint { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed partial class XygnalDbContext
{
    public DbSet<WriteReceipt> WriteReceipts => Set<WriteReceipt>();
    partial void ConfigureReceipts(ModelBuilder model)
    {
        model.Entity<WriteReceipt>().HasKey(x => new { x.WorkspaceId, x.UserId, x.Key });
    }
}
