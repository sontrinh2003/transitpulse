using System.Text;

namespace TransitPulse.Importer;

/// <summary>Minimal streaming CSV reader for GTFS files (header row, quoted fields, BOM).</summary>
public sealed class Csv
{
    private readonly TextReader _reader;
    private readonly Dictionary<string, int> _columns;
    private List<string> _row = [];

    public Csv(TextReader reader)
    {
        _reader = reader;
        var header = ReadRow() ?? throw new GtfsImportException("Empty GTFS file");
        _columns = header
            .Select((name, i) => (Name: name.Trim().TrimStart('﻿'), i))
            .ToDictionary(x => x.Name, x => x.i, StringComparer.OrdinalIgnoreCase);
    }

    public bool Has(string column) => _columns.ContainsKey(column);

    public bool Read()
    {
        while (ReadRow() is { } row)
        {
            if (row.Count == 1 && row[0].Length == 0) continue; // blank line
            _row = row;
            return true;
        }
        return false;
    }

    public string this[string column] =>
        _columns.TryGetValue(column, out var i) && i < _row.Count ? _row[i].Trim() : "";

    private List<string>? ReadRow()
    {
        var line = _reader.ReadLine();
        if (line is null) return null;

        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var i = 0;
        while (true)
        {
            if (i == line.Length)
            {
                if (!inQuotes) break;
                var next = _reader.ReadLine();
                if (next is null) break;
                field.Append('\n');
                line = next;
                i = 0;
                continue;
            }
            var c = line[i++];
            if (inQuotes)
            {
                if (c == '"' && i < line.Length && line[i] == '"') { field.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { fields.Add(field.ToString()); field.Clear(); }
            else field.Append(c);
        }
        fields.Add(field.ToString());
        return fields;
    }
}
