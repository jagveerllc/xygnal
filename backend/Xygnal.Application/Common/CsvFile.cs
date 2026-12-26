using Microsoft.VisualBasic.FileIO;

namespace Xygnal.Application.Common;

public sealed record RowError(int Row, string Message);

/// <summary>Reads the CSV files that people upload.</summary>
public static class CsvFile
{
    public const int MaxRows = 250;
    public const int MaxBytes = 1_048_576;

    /// <summary>
    /// The rows with their number in the file and the fields by the names in the header, in any case. A row has no fields
    /// when their number is another one than the header's.
    /// </summary>
    /// <param name="mapping">What a field is called in this file, when it isn't its own name.</param>
    public static List<(int Row, Func<string, string?>? Get)> Read(string data, IReadOnlyDictionary<string, string>? mapping)
    {
        using var parser = new TextFieldParser(new StringReader(data.TrimStart('\uFEFF')));
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        var rows = new List<(int, Func<string, string?>?)>();
        try
        {
            var header = parser.ReadFields() ?? [];
            if (header.Length is 0 or > 50 || header.Distinct(StringComparer.OrdinalIgnoreCase).Count() != header.Length)
                throw new RuleException(400, "Use a CSV header with distinct column names.");
            while (!parser.EndOfData)
            {
                if (rows.Count == MaxRows) throw new RuleException(400, $"Import at most {MaxRows} rows.");
                var cells = parser.ReadFields() ?? [];
                rows.Add((rows.Count + 2, cells.Length == header.Length ? Fields(header, cells, mapping) : null));
            }
        }
        catch (MalformedLineException)
        {
            throw new RuleException(400, $"Invalid CSV quoting near row {parser.ErrorLineNumber}.");
        }
        return rows;
    }

    private static Func<string, string?> Fields(string[] header, string[] cells, IReadOnlyDictionary<string, string>? mapping)
    {
        var fields = header.Zip(cells).ToDictionary(p => p.First, p => p.Second, StringComparer.OrdinalIgnoreCase);
        return name => fields.GetValueOrDefault(mapping?.GetValueOrDefault(name) ?? name);
    }
}
