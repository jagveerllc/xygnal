using System.Text;
using Xygnal.Application.Products;

namespace Xygnal.Application.Discovery;

/// <summary>Adds observations that people enter or upload, or shows what adding them would do (<c>Preview</c>).</summary>
public sealed record ImportObservationsCommand(Actor Actor, ImportRequest Input) : IRequest<ImportResult>;

public sealed class ImportObservationsCommandValidator : AbstractValidator<ImportObservationsCommand>
{
    public ImportObservationsCommandValidator()
    {
        RuleFor(x => x.Input.Format).Must(format => format is "manual" or "csv" or "json")
            .WithMessage("Choose manual, CSV or JSON.");
        When(x => x.Input.Format is "csv" or "json", () =>
        {
            RuleFor(x => x.Input.Data).Must(data => data != null && Encoding.UTF8.GetByteCount(data) <= CsvFile.MaxBytes)
                .WithMessage("Supply a CSV or JSON file of at most 1 MiB.");
            RuleFor(x => x.Input.Mapping).Must(mapping => mapping is not { Count: > 7 }).WithMessage("Too many column mappings.");
        });
    }
}

public sealed class ImportObservationsCommandHandler(IXygnalDbContext db, Ingestion ingestion, TimeProvider clock)
    : IRequestHandler<ImportObservationsCommand, ImportResult>
{
    public async Task<ImportResult> Handle(ImportObservationsCommand request, CancellationToken ct)
    {
        var (actor, input) = request;
        Rules.Require(actor.IsMember && actor.Allows("triage"));
        var (rows, errors) = ObservationReader.Parse(input, clock.GetUtcNow());
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var product = await db.Products.GetAsync(actor.WorkspaceId, input.ProductId, ct);
        var source = await db.Sources.SingleOrDefaultAsync(s => s.WorkspaceId == actor.WorkspaceId
            && s.ProductId == product.Id && s.Kind == "manual", ct);
        if (source == null)
        {
            source = SourceRules.New(actor, product, "manual", clock.GetUtcNow());
            if (!input.Preview && rows.Count != 0) db.Sources.Add(source);
        }
        if (source.Status == "paused") throw new RuleException(409, "Workspace imports are paused.");
        var result = await ingestion.IngestAsync(product, source, rows, errors, input.Preview, ct);
        if (!input.Preview && rows.Count != 0)
        {
            await db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);
        }
        return result;
    }
}
