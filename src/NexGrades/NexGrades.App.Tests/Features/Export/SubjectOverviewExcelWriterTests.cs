using System.Globalization;
using System.IO;
using ClosedXML.Excel;
using NexGrades.App.Features.Export;
using NexGrades.Domain.Export;

namespace NexGrades.App.Tests.Features.Export;

public class SubjectOverviewExcelWriterTests
{
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo DeDe = CultureInfo.GetCultureInfo("de-DE");

    private static readonly SubjectOverviewColumn[] Columns =
    [
        new(SubjectOverviewColumnKind.Student, null),
        new(SubjectOverviewColumnKind.BucketGrades, "Written"),
        new(SubjectOverviewColumnKind.BucketAverage, "Written"),
        new(SubjectOverviewColumnKind.SubjectAverage, null),
    ];

    private static SubjectOverviewTable TableOf(params SubjectOverviewRow[] rows) =>
        new("Testkunde", "5A", "2025/26", Columns, rows);

    private static SubjectOverviewRow RowOf(string name, string? tokens, decimal? average, DateOnly? leftOn = null) =>
        new(
            [
                SubjectOverviewCell.FromText(name),
                tokens is null ? SubjectOverviewCell.Empty : SubjectOverviewCell.FromText(tokens),
                SubjectOverviewCell.FromNumber(average),
                SubjectOverviewCell.FromNumber(average),
            ],
            leftOn);

    private static XLWorkbook Write(SubjectOverviewTable table, CultureInfo? culture = null, CultureInfo? formatCulture = null)
    {
        using var stream = new MemoryStream();
        new SubjectOverviewExcelWriter().Write(table, stream, culture ?? EnUs, formatCulture ?? culture ?? EnUs);
        stream.Position = 0;
        return new XLWorkbook(stream);
    }

    [Fact]
    public void Write_CreatesExactlyOneSheet_WithSanitizedName()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", "2", 2.0m)));

        var sheet = Assert.Single(workbook.Worksheets);
        Assert.Equal("Testkunde 5A 2025-26", sheet.Name);
    }

    [Fact]
    public void Write_WritesHeaders_FromColumns()
    {
        using var workbook = Write(TableOf());

        var sheet = workbook.Worksheet(1);
        Assert.Equal("Student", sheet.Cell(1, 1).GetString());
        Assert.Equal("Written", sheet.Cell(1, 2).GetString());
        Assert.Equal("Written average", sheet.Cell(1, 3).GetString());
        Assert.Equal("Subject average", sheet.Cell(1, 4).GetString());
    }

    [Fact]
    public void Write_WritesAveragesAsNumericCells_WithTwoDecimalFormat()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", "2; 3", 2.5m)));

        var sheet = workbook.Worksheet(1);
        var cell = sheet.Cell(2, 3);
        Assert.True(cell.Value.IsNumber);
        Assert.Equal(2.5, cell.Value.GetNumber());
        Assert.Equal("0.00", cell.Style.NumberFormat.Format);
        Assert.True(sheet.Cell(2, 4).Value.IsNumber);
    }

    [Fact]
    public void Write_KeepsAverageFullPrecision_AndOnlyFormatsForDisplay()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", "2", 2.3333m)));

        Assert.Equal(2.3333, workbook.Worksheet(1).Cell(2, 3).Value.GetNumber(), 6);
    }

    [Fact]
    public void Write_LeavesAverageCellEmpty_WhenAverageIsNull()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", null, null)));

        var sheet = workbook.Worksheet(1);
        Assert.True(sheet.Cell(2, 2).IsEmpty());
        Assert.True(sheet.Cell(2, 3).IsEmpty());
        Assert.True(sheet.Cell(2, 4).IsEmpty());
    }

    [Fact]
    public void Write_WritesGradeTokensAsText()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", "2-; 1+; 3", 2.0m)));

        var cell = workbook.Worksheet(1).Cell(2, 2);
        Assert.True(cell.Value.IsText);
        Assert.Equal("2-; 1+; 3", cell.GetString());
        Assert.Equal("@", cell.Style.NumberFormat.Format);
    }

    [Theory]
    [InlineData("=1+1, X")]
    [InlineData("+x")]
    [InlineData("-x")]
    [InlineData("@x")]
    [InlineData("'x")]
    public void Write_KeepsFormulaLikeNamesLiteral_AsText(string name)
    {
        using var workbook = Write(TableOf(RowOf(name, "2", 2.0m)));

        var cell = workbook.Worksheet(1).Cell(2, 1);
        Assert.False(cell.HasFormula);
        Assert.True(cell.Value.IsText);
        Assert.Equal(name, cell.GetString());
    }

    [Fact]
    public void Write_AppendsLeftMarker_ForStudentWhoLeft()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", "2", 2.0m, new DateOnly(2025, 12, 1))), EnUs);

        Assert.Equal("Alpha, Test (left on 12/1/2025)", workbook.Worksheet(1).Cell(2, 1).GetString());
    }

    [Fact]
    public void Write_FormatsLeftMarkerDate_ByUiCulture()
    {
        var table = TableOf(RowOf("Alpha, Test", "2", 2.0m, new DateOnly(2025, 12, 1)));

        using var en = Write(table, EnUs);
        using var de = Write(table, DeDe);

        var enText = en.Worksheet(1).Cell(2, 1).GetString();
        var deText = de.Worksheet(1).Cell(2, 1).GetString();
        Assert.NotEqual(enText, deText);
        Assert.Equal("Alpha, Test (ausgetreten am 01.12.2025)", deText);
    }

    [Fact]
    public void Write_FormatsLeftMarkerDate_ByFormatCulture_NotByUiCulture()
    {
        var table = TableOf(RowOf("Alpha, Test", "2", 2.0m, new DateOnly(2025, 12, 1)));

        using var enGb = Write(table, EnUs, CultureInfo.GetCultureInfo("en-GB"));
        using var deCh = Write(table, DeDe, CultureInfo.GetCultureInfo("de-CH"));

        Assert.Equal("Alpha, Test (left on 01/12/2025)", enGb.Worksheet(1).Cell(2, 1).GetString());
        Assert.Equal("Alpha, Test (ausgetreten am 01.12.2025)", deCh.Worksheet(1).Cell(2, 1).GetString());
    }

    [Fact]
    public void Write_OmitsLeftMarker_ForActiveStudent()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", "2", 2.0m)));

        Assert.Equal("Alpha, Test", workbook.Worksheet(1).Cell(2, 1).GetString());
    }

    [Fact]
    public void Write_WritesGermanHeadersAndMarker_ForGermanUiCulture()
    {
        using var workbook = Write(FinalGradeTable(2.5m, 3m, true), DeDe);

        var sheet = workbook.Worksheet(1);
        Assert.Equal("Schülerin / Schüler", sheet.Cell(1, 1).GetString());
        Assert.Equal("Fachdurchschnitt", sheet.Cell(1, 2).GetString());
        Assert.Equal("Zeugnisnote", sheet.Cell(1, 3).GetString());
        Assert.Equal("Zeugnisnote von der Lehrkraft festgelegt", sheet.Cell(1, 4).GetString());
        Assert.Equal("Ja", sheet.Cell(2, 4).GetString());
    }

    [Fact]
    public void Write_WritesGermanBucketAverageHeader_ForGermanUiCulture()
    {
        using var workbook = Write(TableOf(RowOf("Alpha, Test", "2", 2.0m)), DeDe);

        var sheet = workbook.Worksheet(1);
        Assert.Equal("Written", sheet.Cell(1, 2).GetString());
        Assert.Equal("Durchschnitt Written", sheet.Cell(1, 3).GetString());
    }

    // ---------- Final grade ----------

    private static readonly SubjectOverviewColumn[] FinalGradeColumns =
    [
        new(SubjectOverviewColumnKind.Student, null),
        new(SubjectOverviewColumnKind.SubjectAverage, null),
        new(SubjectOverviewColumnKind.FinalGrade, null),
        new(SubjectOverviewColumnKind.FinalGradeOverridden, null),
    ];

    private static SubjectOverviewTable FinalGradeTable(decimal? average, decimal? finalGrade, bool overridden) =>
        new(
            "Testkunde",
            "5A",
            "2025/26",
            FinalGradeColumns,
            [
                new SubjectOverviewRow(
                    [
                        SubjectOverviewCell.FromText("Alpha, Test"),
                        SubjectOverviewCell.FromNumber(average),
                        SubjectOverviewCell.FromNumber(finalGrade),
                        SubjectOverviewCell.Empty,
                    ],
                    null,
                    overridden),
            ]);

    [Fact]
    public void Write_WritesFinalGradeHeaders()
    {
        using var workbook = Write(FinalGradeTable(null, null, false));

        var sheet = workbook.Worksheet(1);
        Assert.Equal("Subject average", sheet.Cell(1, 2).GetString());
        Assert.Equal("Final grade", sheet.Cell(1, 3).GetString());
        Assert.Equal("Final grade set by teacher", sheet.Cell(1, 4).GetString());
    }

    [Fact]
    public void Write_WritesFinalGradeAsWholeNumber_AndAverageWithTwoDecimals()
    {
        using var workbook = Write(FinalGradeTable(2.5m, 3m, false));

        var sheet = workbook.Worksheet(1);
        Assert.Equal("0.00", sheet.Cell(2, 2).Style.NumberFormat.Format);
        var finalGrade = sheet.Cell(2, 3);
        Assert.True(finalGrade.Value.IsNumber);
        Assert.Equal(3.0, finalGrade.Value.GetNumber());
        Assert.Equal("0", finalGrade.Style.NumberFormat.Format);
    }

    [Theory]
    [InlineData("en-US", "2.46")]
    [InlineData("de-DE", "2,46")]
    public void Write_ShowsAveragesWithTwoDecimals_AndLeavesGradesAsTheyAre(string cultureName, string expectedAverage)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        SubjectOverviewColumn[] columns =
        [
            new(SubjectOverviewColumnKind.Student, null),
            new(SubjectOverviewColumnKind.BucketGrades, "Written"),
            new(SubjectOverviewColumnKind.BucketAverage, "Written"),
            new(SubjectOverviewColumnKind.SubjectAverage, null),
            new(SubjectOverviewColumnKind.FinalGrade, null),
        ];
        var row = new SubjectOverviewRow(
            [
                SubjectOverviewCell.FromText("Alpha, Test"),
                SubjectOverviewCell.FromText("2-"),
                SubjectOverviewCell.FromNumber(2.46m),
                SubjectOverviewCell.FromNumber(2.46m),
                SubjectOverviewCell.FromNumber(2m),
            ],
            null);

        using var workbook = Write(new SubjectOverviewTable("Testkunde", "5A", "2025/26", columns, [row]), culture);

        var sheet = workbook.Worksheet(1);
        var grade = sheet.Cell(2, 2);
        Assert.True(grade.Value.IsText);
        Assert.Equal("2-", grade.GetString());
        Assert.Equal("@", grade.Style.NumberFormat.Format);

        foreach (var average in new[] { sheet.Cell(2, 3), sheet.Cell(2, 4) })
        {
            Assert.True(average.Value.IsNumber);
            Assert.Equal(2.46, average.Value.GetNumber());
            Assert.Equal("0.00", average.Style.NumberFormat.Format);
            Assert.Equal(expectedAverage, average.GetFormattedString(culture));
        }

        var finalGrade = sheet.Cell(2, 5);
        Assert.True(finalGrade.Value.IsNumber);
        Assert.Equal(2.0, finalGrade.Value.GetNumber());
        Assert.Equal("0", finalGrade.Style.NumberFormat.Format);
        Assert.Equal("2", finalGrade.GetFormattedString(culture));
    }

    [Fact]
    public void Write_WritesYesAsText_ForAnOverriddenFinalGrade()
    {
        using var workbook = Write(FinalGradeTable(2.0m, 4m, true));

        var cell = workbook.Worksheet(1).Cell(2, 4);
        Assert.True(cell.Value.IsText);
        Assert.Equal("Yes", cell.GetString());
        Assert.Equal("@", cell.Style.NumberFormat.Format);
    }

    [Fact]
    public void Write_LeavesFinalGradeAndMarkerEmpty_WhenThereIsNone()
    {
        using var workbook = Write(FinalGradeTable(null, null, false));

        var sheet = workbook.Worksheet(1);
        Assert.True(sheet.Cell(2, 3).IsEmpty());
        Assert.True(sheet.Cell(2, 4).IsEmpty());
    }

    [Fact]
    public void Write_LeavesMarkerEmpty_ForAProposedFinalGrade()
    {
        using var workbook = Write(FinalGradeTable(2.0m, 2m, false));

        var sheet = workbook.Worksheet(1);
        Assert.Equal(2.0, sheet.Cell(2, 3).Value.GetNumber());
        Assert.True(sheet.Cell(2, 4).IsEmpty());
    }
}
