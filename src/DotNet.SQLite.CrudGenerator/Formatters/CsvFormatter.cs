#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Globalization;
using System.Reflection;
using System.Text;

namespace DotNet.SQLite.CrudGenerator.Formatters;

/// <summary>
/// Formats data to CSV (Comma-Separated Values).
/// Handles escaping, quoting, and custom delimiters.
/// Supports both single objects (as single row) and collections.
/// </summary>
public sealed class CsvFormatter : IFormatter
{
    private readonly string _delimiter;
    private readonly bool _includeHeaders;
    private readonly string _quote = "\"";
    private readonly string _newLine = Environment.NewLine;

    public CsvFormatter(string delimiter = ",", bool includeHeaders = true)
    {
        _delimiter = delimiter;
        _includeHeaders = includeHeaders;
    }

    public string Format<T>(T data) where T : class
    {
        try
        {
            var items = new[] { data };
            return Format<T>(items);
        }
        catch (Exception ex)
        {
            throw new FormattingException($"Failed to format data as CSV: {ex.Message}", ex);
        }
    }

    public string Format<T>(IEnumerable<T> items) where T : class
    {
        try
        {
            if (items is null || !items.Any())
                return string.Empty;

            var itemList = items.ToList();
            var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);

            var sb = new StringBuilder();

            // Add header row
            if (_includeHeaders)
            {
                var headers = properties.Select(p => EscapeValue(p.Name));
                sb.AppendLine(string.Join(_delimiter, headers));
            }

            // Add data rows
            foreach (var item in itemList)
            {
                var values = properties.Select(p => EscapeValue(FormatValue(p.GetValue(item))));
                sb.AppendLine(string.Join(_delimiter, values));
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            throw new FormattingException($"Failed to format collection as CSV: {ex.Message}", ex);
        }
    }

    public async Task<string> FormatAsync<T>(T data) where T : class
    {
        return await Task.FromResult(Format(data));
    }

    public async Task<string> FormatAsync<T>(IEnumerable<T> items) where T : class
    {
        return await Task.FromResult(Format(items));
    }

    public T? Parse<T>(string csv) where T : class
    {
        try
        {
            var records = ReadRecords(csv);
            if (records.Count < 2)
                return null;

            return MapToObject<T>(records[0], records[1]);
        }
        catch (Exception ex)
        {
            throw new FormattingException($"Failed to parse CSV: {ex.Message}", ex);
        }
    }

    public IEnumerable<T>? ParseCollection<T>(string csv) where T : class
    {
        try
        {
            var records = ReadRecords(csv);
            if (records.Count == 0)
                return null;

            var headers = records[0];
            var items = new List<T>();

            for (int i = _includeHeaders ? 1 : 0; i < records.Count; i++)
            {
                var item = MapToObject<T>(headers, records[i]);
                if (item is not null)
                    items.Add(item);
            }

            return items;
        }
        catch (Exception ex)
        {
            throw new FormattingException($"Failed to parse CSV collection: {ex.Message}", ex);
        }
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };
    }

    private string EscapeValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        if (value.Contains(_delimiter) || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return _quote + value.Replace("\"", "\"\"") + _quote;
        }

        return value;
    }

    /// <summary>
    /// Single-pass RFC 4180 reader. Delimiters and line breaks inside quoted fields are
    /// part of the field value; blank lines outside quotes are skipped.
    /// </summary>
    private List<List<string>> ReadRecords(string text)
    {
        var records = new List<List<string>>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var recordHasQuote = false;

        void EndRecord()
        {
            fields.Add(field.ToString());
            records.Add(new List<string>(fields));
            fields.Clear();
            field.Clear();
            recordHasQuote = false;
        }

        var i = 0;
        while (i < text.Length)
        {
            var ch = text[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }

                    inQuotes = false;
                }
                else
                {
                    field.Append(ch);
                }

                i++;
                continue;
            }

            if (ch == '"')
            {
                inQuotes = true;
                recordHasQuote = true;
                i++;
            }
            else if (_delimiter.Length > 0
                && i + _delimiter.Length <= text.Length
                && string.CompareOrdinal(text, i, _delimiter, 0, _delimiter.Length) == 0)
            {
                fields.Add(field.ToString());
                field.Clear();
                i += _delimiter.Length;
            }
            else if (ch == '\r' || ch == '\n')
            {
                i += ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;

                if (fields.Count > 0 || field.Length > 0 || recordHasQuote)
                    EndRecord();
            }
            else
            {
                field.Append(ch);
                i++;
            }
        }

        if (fields.Count > 0 || field.Length > 0 || recordHasQuote)
            EndRecord();

        return records;
    }

    private static object? ConvertValue(string value, Type targetType)
    {
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlying == typeof(DateTime))
            return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        if (underlying == typeof(DateTimeOffset))
            return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);

        return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
    }

    private T? MapToObject<T>(List<string> headers, List<string> values) where T : class
    {
        var obj = Activator.CreateInstance<T>();
        if (obj is null)
            return null;

        var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        for (int i = 0; i < headers.Count && i < values.Count; i++)
        {
            var property = properties.FirstOrDefault(p => p.Name.Equals(headers[i], StringComparison.OrdinalIgnoreCase));
            if (property is not null && property.CanWrite)
            {
                try
                {
                    var value = ConvertValue(values[i], property.PropertyType);
                    property.SetValue(obj, value);
                }
                catch
                {
                    // Skip conversion errors
                }
            }
        }

        return obj;
    }
}
