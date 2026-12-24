using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;

namespace Platform.ServiceKit;

public record ExcelColumn<T>(string HeaderEn, string HeaderAr, Func<T, XLCellValue> Value, string? Format = null);

/// <summary>Excel download with English or Arabic headings. Arabic sheets open right-to-left.</summary>
public static class ExcelExport
{
    /// <summary>Largest export allowed. Ask users to filter rather than raising this without checking memory.</summary>
    public const int MaxRows = 50_000;
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static IResult File<T>(string name, string? lang, IReadOnlyList<T> rows, params ExcelColumn<T>[] columns)
    {
        if (rows.Count > MaxRows) throw AppException.Invalid("export_too_large", $"Exports are limited to {MaxRows} rows. Narrow the filter.");
        var arabic = lang == "ar";
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Data");
        sheet.RightToLeft = arabic;
        for (var c = 0; c < columns.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = arabic ? columns[c].HeaderAr : columns[c].HeaderEn;
            for (var r = 0; r < rows.Count; r++) sheet.Cell(r + 2, c + 1).Value = columns[c].Value(rows[r]);
            if (columns[c].Format is { } f) sheet.Column(c + 1).Style.NumberFormat.Format = f;
            sheet.Column(c + 1).Width = 22;
        }
        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Range(1, 1, rows.Count + 1, columns.Length).SetAutoFilter();
        var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        return Results.File(stream, ContentType, $"{name}.xlsx");
    }
}
