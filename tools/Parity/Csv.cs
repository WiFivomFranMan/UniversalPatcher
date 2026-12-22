using System.Text;

namespace Parity;

public static class Csv
{
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, any = false;
        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"') { quoted = true; any = true; }
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); any = true; }
            else if (c == '\n')
            {
                if (any || field.Length > 0) { row.Add(field.ToString()); rows.Add(row.ToArray()); }
                row.Clear(); field.Clear(); any = false;
            }
            else if (c != '\r') field.Append(c);
        }
        if (any || field.Length > 0) { row.Add(field.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    /// <summary>Rows as dictionaries, using the first row as header. Lines starting with # are comments.</summary>
    public static List<Dictionary<string, string>> ParseTable(string text)
    {
        var rows = Parse(text).Where(r => !r[0].StartsWith('#')).ToList();
        if (rows.Count == 0)
            return new();
        string[] header = rows[0];
        return rows.Skip(1).Select(r => header.Select((h, i) => (h, v: i < r.Length ? r[i] : "")).ToDictionary(x => x.h, x => x.v)).ToList();
    }

    public static string Write(IEnumerable<string> header, IEnumerable<IEnumerable<string>> rows)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(',', header)).Append('\n');
        foreach (var r in rows)
            sb.Append(string.Join(',', r.Select(Quote))).Append('\n');
        return sb.ToString();
    }

    private static string Quote(string s)
    {
        s = s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        return s.IndexOfAny(new[] { ',', '"' }) >= 0 || s.StartsWith('#') || s != s.Trim() ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
