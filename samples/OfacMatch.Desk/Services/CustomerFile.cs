namespace OfacMatch.Desk.Services;

/// <summary>Reads a customer file (CSV with a header row) into rows to screen.</summary>
public static class CustomerFile
{
    public const int MaxRows = 5000;

    public const string Example =
        "customerId,accountId,name,type,dateOfBirth,yearOfBirth,country,nationality,email,idNumbers,source\n" +
        "CUST-000301,CHK-005001,Maria Lopez Garcia,Individual,1981-06-14,,United States,Mexico,m.lopez@example.com,ZZ1234567,Account opening form\n" +
        "CUST-000302,BUS-000077,Harbor Freight Logistics LLC,Entity,,,United States,,,ZZ-7730118; ZZ-0099182,Business account application\n";

    private static readonly Dictionary<string, Action<CustomerInput, string>> Columns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["customerId"] = (r, v) => r.CustomerId = v,
        ["accountId"] = (r, v) => r.AccountId = v,
        ["name"] = (r, v) => r.Name = v,
        ["type"] = (r, v) => r.Type = v,
        ["dateOfBirth"] = (r, v) => r.DateOfBirth = v,
        ["yearOfBirth"] = (r, v) => r.YearOfBirth = v,
        ["country"] = (r, v) => r.Country = v,
        ["nationality"] = (r, v) => r.Nationality = v,
        ["email"] = (r, v) => r.Email = v,
        ["idNumber"] = AddIdNumbers,
        ["idNumbers"] = AddIdNumbers,
        ["source"] = (r, v) => r.Source = v,
        ["reference"] = (r, v) => r.Reference = v,
    };

    // A file can have both columns, and a cell can hold several numbers separated by semicolons.
    private static void AddIdNumbers(CustomerInput row, string value) =>
        row.IdNumbers = row.IdNumbers is null ? value : row.IdNumbers + "; " + value;

    public static List<CustomerInput> Read(string text)
    {
        if (text.Contains('\uFFFD'))
        {
            throw new InputException("The file is not saved as UTF-8, so letters such as é or ñ would be lost. In Excel, save it as \"CSV UTF-8 (Comma delimited)\".");
        }

        var lines = Parse(text).Where(l => l.Any(f => f.Trim().Length > 0)).ToList();
        if (lines.Count == 0)
        {
            throw new InputException("The file is empty.");
        }

        var header = lines[0].Select(h => h.Trim().TrimStart('﻿')).ToList();
        var unknown = header.Where(h => h.Length > 0 && !Columns.ContainsKey(h)).ToList();
        if (unknown.Count > 0)
        {
            throw new InputException($"Unknown column(s): {string.Join(", ", unknown)}. The columns are: {string.Join(", ", Columns.Keys)}.");
        }

        if (header.Where(h => h.Length > 0).GroupBy(h => h, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new InputException($"The column {twice.Key} is in the file more than once.");
        }

        if (!header.Contains("customerId", StringComparer.OrdinalIgnoreCase) || !header.Contains("name", StringComparer.OrdinalIgnoreCase))
        {
            throw new InputException("The file needs at least the columns customerId and name.");
        }

        if (lines.Count - 1 > MaxRows)
        {
            throw new InputException($"The file has {lines.Count - 1} rows; at most {MaxRows} are screened at once. Split the file.");
        }

        var rows = new List<CustomerInput>();
        foreach (var line in lines.Skip(1))
        {
            var row = new CustomerInput();
            for (var i = 0; i < header.Count && i < line.Count; i++)
            {
                if (Columns.TryGetValue(header[i], out var set) && line[i].Trim().Length > 0)
                {
                    set(row, line[i].Trim());
                }
            }

            // A comma in a name without quotes moves the rest of the row, so nothing in such a row can be trusted.
            if (line.Count > header.Count)
            {
                row.Problem = $"The row has {line.Count} cells and the header has {header.Count}. Put a value that has a comma in it in quotes, or remove the empty cells at the end of the row.";
            }
            else if (line.Where((cell, i) => header[i].Length == 0 && cell.Trim().Length > 0).FirstOrDefault() is { } unnamed)
            {
                row.Problem = $"The value \"{unnamed.Trim()}\" is in a column without a heading.";
            }

            rows.Add(row);
        }

        return rows;
    }

    // RFC 4180: commas, quoted fields with doubled quotes, and line breaks inside quotes.
    private static IEnumerable<List<string>> Parse(string text)
    {
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        var quoted = false;
        var closed = false; // the field had quotes, and they are closed
        int line = 1, opened = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            line += ch == '\n' ? 1 : 0;
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                    closed = true;
                }
                else
                {
                    field.Append(ch);
                }
            }
            else if (ch == '"' && !closed && string.IsNullOrWhiteSpace(field.ToString()))
            {
                // Only at the start of a field; elsewhere a quote is an ordinary character, as in 5".
                field.Clear();
                quoted = true;
                opened = line;
            }
            else if (closed && ch is not (',' or '\r' or '\n') && !char.IsWhiteSpace(ch))
            {
                throw new InputException($"A quote that opens in line {opened} closes in the middle of a value in line {line}. One quote is missing, or a quote inside a value is not doubled.");
            }
            else if (ch == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
                closed = false;
            }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                fields.Add(field.ToString());
                field.Clear();
                closed = false;
                yield return fields;
                fields = [];
            }
            else
            {
                field.Append(ch);
            }
        }

        if (quoted)
        {
            throw new InputException($"A quote that opens in line {opened} is never closed, so the rows after it cannot be read.");
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            yield return fields;
        }
    }
}
