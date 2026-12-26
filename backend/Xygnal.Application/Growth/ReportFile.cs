using Jagveer.Platform.Contracts.Formats;

namespace Xygnal.Application.Growth;

/// <summary>A report as a file for a spreadsheet, with one row for each action.</summary>
public static class ReportFile
{
    public static string Write(Report report)
    {
        string[] kinds = RecordOutcomeCommandValidator.Kinds;
        return Csv.ByteOrderMark
            + Csv.Line(["Done", "Product", "Kind", "Action", "Link", "Minutes", "Spend USD", "Sales USD", .. kinds])
            + string.Concat(report.Rows.Select(r => Csv.Line([r.DoneAt, r.Product, r.Kind, r.Title, r.Url, r.Minutes,
                r.SpendCents / 100m, r.SalesCents / 100m, .. kinds.Select(k => (object?)r.Results.FirstOrDefault(t => t.Kind == k)?.Count ?? 0)])));
    }
}
