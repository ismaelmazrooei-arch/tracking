using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using VisitorTracking.Api.DTOs;

namespace VisitorTracking.Api.Services;

internal static class CustomerCsv
{
    private const int MaxImportRows = 500;
    private static readonly string[] Header = ["customerCode", "firstName", "lastName", "businessName", "mobile", "phone",
        "address", "postalCode", "categoryId", "description", "latitude", "longitude", "isActive"];

    public static (List<(long Number, CustomerInput Input)> Rows, string? Error) Read(Stream stream, CancellationToken ct)
    {
        using var parser = new TextFieldParser(stream, new UTF8Encoding(false, true), true, leaveOpen: true);
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        parser.TrimWhiteSpace = false;
        var rows = new List<(long, CustomerInput)>();
        try
        {
            if (parser.ReadFields() is not { } header || !header.SequenceEqual(Header, StringComparer.OrdinalIgnoreCase))
                return ([], "The CSV header does not match the customer template.");

            while (!parser.EndOfData)
            {
                ct.ThrowIfCancellationRequested();
                if (rows.Count >= MaxImportRows)
                    return ([], $"Import at most {MaxImportRows} customers at a time.");
                var line = parser.LineNumber;
                var fields = parser.ReadFields();
                if (fields?.Length != Header.Length || !TryRow(fields, out var input))
                    return ([], $"CSV row {line} has invalid columns or values.");
                rows.Add((line, input));
            }
        }
        catch (MalformedLineException)
        {
            return ([], $"CSV row {parser.ErrorLineNumber} is malformed.");
        }
        catch (DecoderFallbackException)
        {
            return ([], "The customer file must be UTF-8 CSV.");
        }

        return rows.Count == 0 ? ([], "The CSV file does not contain any customer records.") : (rows, null);
    }

    public static byte[] Write(IEnumerable<CustomerDetail> customers)
    {
        var csv = new StringBuilder("\uFEFF");
        csv.AppendJoin(',', Header).Append("\r\n");
        foreach (var row in customers)
        {
            var business = string.IsNullOrEmpty(row.BusinessName) && string.IsNullOrEmpty(row.FirstName) &&
                string.IsNullOrEmpty(row.LastName) ? row.Customer.Name : row.BusinessName;
            string[] fields =
            [
                Cell(row.Customer.CustomerCode), Cell(row.FirstName), Cell(row.LastName), Cell(business),
                Cell(row.Mobile), Cell(row.Phone), Cell(row.Address), Cell(row.PostalCode), row.CategoryId?.ToString() ?? "",
                Cell(row.Description), row.Latitude?.ToString("R", CultureInfo.InvariantCulture) ?? "",
                row.Longitude?.ToString("R", CultureInfo.InvariantCulture) ?? "", row.Customer.IsActive ? "true" : "false"
            ];
            csv.AppendJoin(',', fields).Append("\r\n");
        }
        return Encoding.UTF8.GetBytes(csv.ToString());
    }

    private static bool TryRow(string[] fields, out CustomerInput input)
    {
        input = null!;
        if (!double.TryParse(fields[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude) ||
            !double.TryParse(fields[11], NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude) ||
            !bool.TryParse(fields[12], out var active))
            return false;
        Guid? categoryId = null;
        if (!string.IsNullOrWhiteSpace(fields[8]))
        {
            if (!Guid.TryParse(fields[8], out var id))
                return false;
            categoryId = id;
        }
        input = new CustomerInput
        {
            CustomerCode = Text(fields[0]) ?? "", FirstName = Text(fields[1]), LastName = Text(fields[2]),
            BusinessName = Text(fields[3]), Mobile = Text(fields[4]), Phone = Text(fields[5]), Address = Text(fields[6]),
            PostalCode = Text(fields[7]), CategoryId = categoryId, Description = Text(fields[9]),
            Latitude = latitude, Longitude = longitude, IsActive = active
        };
        return true;
    }

    internal static string Cell(string value)
    {
        if (value.StartsWith('\'') || IsFormula(value))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string? Text(string value)
    {
        if (value.StartsWith('\'') && (value.AsSpan(1).StartsWith("'") || IsFormula(value[1..])))
            value = value[1..];
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static bool IsFormula(string value) =>
        value.TrimStart() is { Length: > 0 } text && text[0] is '=' or '+' or '-' or '@';
}
