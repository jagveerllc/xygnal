using AiRequest = Xygnal.Domain.Ai.AiRequest;

namespace Xygnal.Infrastructure;

public sealed partial class XygnalDbContext
{
    public DbSet<AiRequest> AiRequests => Set<AiRequest>();
    public DbSet<Xygnal.Domain.Ai.PostJudgementDay> PostJudgementDays => Set<Xygnal.Domain.Ai.PostJudgementDay>();

    partial void ConfigureAi(ModelBuilder model)
    {
        model.Entity<Xygnal.Domain.Ai.PostJudgementDay>().HasKey(r => new { r.WorkspaceId, r.Day });
        model.Entity<AiRequest>().HasIndex(r => new { r.WorkspaceId, r.At });
    }
}
