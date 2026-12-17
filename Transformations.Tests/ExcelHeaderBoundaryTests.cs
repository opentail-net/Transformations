using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using NUnit.Framework;
using Transformations.Text;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace Transformations.Tests;

[TestFixture]
public class ExcelHeaderBoundaryTests
{
    [TestCase(TableMode.KeyValue, "Account: 123")]
    [TestCase(TableMode.Markdown, "| Account |")]
    [TestCase(TableMode.Csv, "Account\n123")]
    public void HiddenFirstRow_DoesNotSupplyDroppedHeaders(TableMode mode, string expected)
    {
        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = doc.AddWorkbookPart();
            workbook.Workbook = new S.Workbook(new S.Sheets());
            var sheet = workbook.AddNewPart<WorksheetPart>();
            S.Row Row(uint index, string text, bool hidden = false) => new(
                new S.Cell { CellReference = $"A{index}", DataType = S.CellValues.InlineString,
                    InlineString = new S.InlineString(new S.Text(text)) })
                { RowIndex = index, Hidden = hidden ? true : null };
            sheet.Worksheet = new S.Worksheet(new S.SheetData(Row(1, "secret", true), Row(2, "Account"), Row(3, "123")));
            workbook.Workbook.Sheets!.Append(new S.Sheet { Name = "Main", SheetId = 1, Id = workbook.GetIdOfPart(sheet) });
        }

        var result = new ExcelExtractor().ExtractText(stream.ToArray(),
            new ExtractionOptions { HiddenText = HiddenTextMode.Drop, TableMode = mode });
        Assert.That(result.Replace("\r\n", "\n"), Does.Contain(expected));
        Assert.That(result, Does.Not.Contain("secret"));
    }
}