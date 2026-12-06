using System.Globalization;
using System.IO.Compression;
using System.Xml;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

internal static class VisitSpreadsheet
{
    private const string SheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal static readonly string[] Columns =
        ["date", "visitor", "teamId", "supervisorId", "zoneId", "customer", "status", "startedAt", "endedAt", "minutes", "checkInMetres", "notes"];

    public static string[] Values(VisitReportRow row)
    {
        var format = CultureInfo.InvariantCulture;
        return [row.Date.ToString("yyyy-MM-dd", format), row.VisitorName, row.TeamId.ToString(),
            row.SupervisorId?.ToString() ?? "", row.ZoneId.ToString(), row.CustomerName, row.Status,
            row.StartedAt?.ToString("O", format) ?? "", row.EndedAt?.ToString("O", format) ?? "",
            (row.EndedAt - row.StartedAt)?.TotalMinutes.ToString("F2", format) ?? "",
            row.CheckInDistanceMetres?.ToString("F2", format) ?? "", row.Notes ?? ""];
    }

    public static byte[] Write(IEnumerable<VisitReportRow> rows)
    {
        using var buffer = new MemoryStream();
        using (var file = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(file, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/visits.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            Part(file, "_rels/.rels", $"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="{Relationships}/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Part(file, "xl/workbook.xml", $"""
                <workbook xmlns="{SheetNamespace}" xmlns:r="{Relationships}">
                  <sheets><sheet name="Visits" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            Part(file, "xl/_rels/workbook.xml.rels", $"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="{Relationships}/worksheet" Target="worksheets/visits.xml"/>
                </Relationships>
                """);
            using var sheet = file.CreateEntry("xl/worksheets/visits.xml").Open();
            using var writer = XmlWriter.Create(sheet);
            writer.WriteStartElement("worksheet", SheetNamespace);
            writer.WriteStartElement("sheetData", SheetNamespace);
            WriteRow(writer, Columns);
            foreach (var row in rows) WriteRow(writer, Values(row));
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        return buffer.ToArray();
    }

    private static void Part(ZipArchive file, string path, string content)
    {
        using var stream = new StreamWriter(file.CreateEntry(path).Open(), new System.Text.UTF8Encoding(false));
        stream.Write(content);
    }

    private static void WriteRow(XmlWriter writer, string[] fields)
    {
        writer.WriteStartElement("row", SheetNamespace);
        foreach (var field in fields)
        {
            writer.WriteStartElement("c", SheetNamespace);
            writer.WriteAttributeString("t", "inlineStr");
            writer.WriteStartElement("is", SheetNamespace);
            writer.WriteStartElement("t", SheetNamespace);
            writer.WriteAttributeString("xml", "space", null, "preserve");
            foreach (var rune in field.EnumerateRunes())
            {
                if (!rune.IsBmp || XmlConvert.IsXmlChar((char)rune.Value)) writer.WriteString(rune.ToString());
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }
}
