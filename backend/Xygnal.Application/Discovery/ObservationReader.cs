using System.Globalization;
using System.Text.Json;

namespace Xygnal.Application.Discovery;

public static class ObservationReader
{
    public static Observation Validate(Observation row, DateTimeOffset now)
    {
        if (row.UpdatedAt > now.AddMinutes(5) || row.PublishedAt > now.AddMinutes(5))
            throw new RuleException(400, "A timestamp is in the future.");
        var url = WebAddress.Link(row.Url);
        if (row.Withdrawn && string.IsNullOrWhiteSpace(row.Key) && url == null)
            throw new RuleException(400, "A withdrawal must provide the original key or URL.");
        return row with
        {
            Key = Rules.Clean(Rules.Text(row.Key, 0, 2048, "Key")),
            Title = Rules.Text(row.Title, row.Withdrawn ? 0 : 1, 300, "Title"),
            Text = Rules.Clean(Rules.Text(row.Text, 0, 4000, "Text")), Url = url, Origin = WebAddress.Link(row.Origin),
            PublishedAt = row.PublishedAt?.ToUniversalTime(), UpdatedAt = row.UpdatedAt?.ToUniversalTime()
        };
    }

    public static string GroupKey(Observation row) => Hashing.Sha256(row.Group ??
        (row.Url != null ? Canonical(row.Url) : "title:" + row.Title.Trim().ToLowerInvariant()));

    private static string Canonical(string value)
    {
        var uri = new Uri(value);
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(q => !q.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) && !q.StartsWith("fbclid="));
        return uri.IdnHost + uri.AbsolutePath.TrimEnd('/') + "?" + string.Join("&", query);
    }

    /// <summary>Reads a validated import. A row that can't be read becomes an error, not a failure of the file.</summary>
    public static (List<Observation> Items, List<RowError> Errors) Parse(ImportRequest request, DateTimeOffset now)
    {
        if (request.Format == "manual")
            return ([Validate(new(request.Title ?? "", request.Text, request.Url, request.Deadline, request.Key,
                Withdrawn: request.Withdrawn), now)], []);
        var data = request.Data!;
        var rows = new List<Observation>();
        var errors = new List<RowError>();
        void ParseRow(int index, Func<string, string?> Get)
        {
            try
            {
                DateOnly? deadline = null;
                if (!string.IsNullOrWhiteSpace(Get("deadline")))
                    deadline = DateOnly.ParseExact(Get("deadline")!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var withdrawn = false;
                if (!string.IsNullOrWhiteSpace(Get("withdrawn")) && !bool.TryParse(Get("withdrawn"), out withdrawn))
                    throw new RuleException(400, "Use true or false for withdrawn.");
                rows.Add(Validate(new(Get("title") ?? "", Get("text"), Get("url"), deadline, Get("key"),
                    Withdrawn: withdrawn), now));
            }
            catch (FormatException) { errors.Add(new(index, "Use YYYY-MM-DD for the deadline.")); }
            catch (RuleException e) { errors.Add(new(index, e.Message)); }
        }

        if (request.Format == "csv")
        {
            foreach (var (row, get) in CsvFile.Read(data, request.Mapping))
            {
                if (get == null) errors.Add(new(row, "The number of columns differs from the header."));
                else ParseRow(row, get);
            }
        }
        else
        {
            try
            {
                using var doc = JsonDocument.Parse(data, new() { MaxDepth = 4 });
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() > CsvFile.MaxRows)
                    throw new RuleException(400, $"Supply an array of at most {CsvFile.MaxRows} objects.");
                var i = 0;
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    ++i;
                    if (item.ValueKind != JsonValueKind.Object) { errors.Add(new(i, "Use an object.")); continue; }
                    var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                    if (item.EnumerateObject().Any(p => fields.Count >= 50
                        || p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                        || !fields.TryAdd(p.Name, p.Value.ToString())))
                        errors.Add(new(i, "Use distinct fields with scalar values."));
                    else ParseRow(i, name => fields.GetValueOrDefault(request.Mapping?.GetValueOrDefault(name) ?? name));
                }
            }
            catch (JsonException) { throw new RuleException(400, "Invalid JSON file."); }
        }
        if (rows.Count + errors.Count == 0) throw new RuleException(400, "The file has no rows.");
        return (rows, errors);
    }
}
