using System.Globalization;
using NexGrades.App.Localization;

namespace NexGrades.App.Features.Grades;

/// <summary>
/// Describes one grid column of the grade sheet. The columns are rebuilt from a list of these because a
/// <c>DataGrid</c> cannot bind its <c>Columns</c>. Cells are bound by index, so the index properties tell the
/// behavior which element of <see cref="GradeSheetRow.Cells"/> or <see cref="GradeSheetRow.Buckets"/> to show.
/// </summary>
public sealed class GradeSheetColumn
{
    /// <summary>What the column shows.</summary>
    public required GradeSheetColumnKind Kind { get; init; }

    /// <summary>The header text; for an assessment its title.</summary>
    public required string Header { get; init; }

    /// <summary>The header's second line: an assessment's date, formatted for the current culture. Empty otherwise.</summary>
    public string SubHeader { get; init; } = string.Empty;

    /// <summary>The path of the bucket the column belongs to (its name, for a top-level bucket); empty for the student and subject columns.</summary>
    public string BucketName { get; init; } = string.Empty;

    /// <summary>
    /// For an assessment column of a sheet with subcategories the same path as <see cref="BucketName"/>, so that alike
    /// titles in alike-named subcategories sound different; empty for a flat sheet, whose names stay short.
    /// </summary>
    public string SpokenBucketPath { get; init; } = string.Empty;

    /// <summary>The id of the bucket the column belongs to, if any.</summary>
    public int? BucketId { get; init; }

    /// <summary>For an assessment column the assessment's id.</summary>
    public int? AssessmentId { get; init; }

    /// <summary>For an assessment column its title; used to prefill the edit form.</summary>
    public string AssessmentTitle { get; init; } = string.Empty;

    /// <summary>For an assessment column its date; used to prefill the edit form.</summary>
    public DateOnly? AssessmentDate { get; init; }

    /// <summary>True for an assessment column whose assessment is voided (shown only with "show voided").</summary>
    public bool IsVoided { get; init; }

    /// <summary>For an assessment column the index into <see cref="GradeSheetRow.Cells"/>; otherwise -1.</summary>
    public int CellIndex { get; init; } = -1;

    /// <summary>For a bucket column the index into <see cref="GradeSheetRow.Buckets"/>; otherwise -1.</summary>
    public int BucketIndex { get; init; } = -1;

    /// <summary>
    /// The binding path, relative to a <see cref="GradeSheetRow"/>, of the text this column shows. Editable only
    /// for assessment and final grade columns.
    /// </summary>
    public string BindingPath => Kind switch
    {
        GradeSheetColumnKind.Student => nameof(GradeSheetRow.StudentName),
        GradeSheetColumnKind.Assessment => CellPath(nameof(GradeCellViewModel.Text)),
        GradeSheetColumnKind.OtherGrades => string.Create(CultureInfo.InvariantCulture, $"{nameof(GradeSheetRow.Buckets)}[{BucketIndex}].{nameof(GradeSheetBucketCell.OtherGradesText)}"),
        GradeSheetColumnKind.BucketAverage => string.Create(CultureInfo.InvariantCulture, $"{nameof(GradeSheetRow.Buckets)}[{BucketIndex}].{nameof(GradeSheetBucketCell.AverageText)}"),
        GradeSheetColumnKind.ProposedFinalGrade => nameof(GradeSheetRow.ProposalText),
        GradeSheetColumnKind.FinalGrade => string.Create(CultureInfo.InvariantCulture, $"{nameof(GradeSheetRow.FinalGrade)}.{nameof(FinalGradeCellViewModel.Text)}"),
        _ => nameof(GradeSheetRow.SubjectAverageText),
    };

    /// <summary>
    /// The binding path, relative to a <see cref="GradeSheetRow"/>, of a property of this assessment column's
    /// <see cref="GradeCellViewModel"/>.
    /// </summary>
    /// <param name="propertyName">The cell property, for example <c>VisualState</c>.</param>
    /// <returns>The path.</returns>
    public string CellPath(string propertyName) =>
        string.Create(CultureInfo.InvariantCulture, $"{nameof(GradeSheetRow.Cells)}[{CellIndex}].{propertyName}");

    /// <summary>
    /// The binding path, relative to a <see cref="GradeSheetRow"/>, of a property of this column's editable cell:
    /// the assessment's <see cref="GradeCellViewModel"/>, or the row's <see cref="FinalGradeCellViewModel"/> for the
    /// final grade column.
    /// </summary>
    /// <param name="propertyName">The cell property, for example <c>VisualState</c>.</param>
    /// <returns>The path.</returns>
    public string EditableCellPath(string propertyName) =>
        Kind == GradeSheetColumnKind.FinalGrade
            ? string.Create(CultureInfo.InvariantCulture, $"{nameof(GradeSheetRow.FinalGrade)}.{propertyName}")
            : CellPath(propertyName);

    /// <summary>
    /// Screen reader name of the column header: for an assessment its title and date, and its category in a sheet with
    /// subcategories; otherwise the header text.
    /// </summary>
    public string AutomationName => Kind switch
    {
        GradeSheetColumnKind.Assessment when SubHeader.Length > 0 && SpokenBucketPath.Length > 0 =>
            TextResources.Format("Grades_Column_Assessment_Nested_A11y_Format", Header, SubHeader, SpokenBucketPath),
        GradeSheetColumnKind.Assessment when SubHeader.Length > 0 =>
            TextResources.Format("Grades_Column_Assessment_A11y_Format", Header, SubHeader),
        _ => Header,
    };

    /// <summary>
    /// Screen reader name of one cell of this column: the student, the column's <see cref="AutomationName"/> (for an
    /// assessment its title and date) and the displayed value, or a localized word when the cell is empty. A cell
    /// is empty when its text is null, blank or the <see cref="GradeAverageFormatter.Missing"/> placeholder.
    /// </summary>
    /// <param name="studentName">The row's student name.</param>
    /// <param name="cellText">The text the cell displays.</param>
    /// <param name="isVoided">Whether the cell's grade is voided, which the name then says.</param>
    /// <returns>The accessible name.</returns>
    public string CellAutomationName(string? studentName, string? cellText, bool isVoided = false) =>
        TextResources.Format(
            isVoided ? "Grades_Cell_Voided_AutomationName_Format" : "Grades_Cell_AutomationName_Format",
            studentName ?? string.Empty,
            AutomationName,
            string.IsNullOrWhiteSpace(cellText) || cellText.Trim() == GradeAverageFormatter.Missing
                ? TextResources.Text("Grades_Cell_Empty")
                : cellText);

    /// <summary>True for the final grade column; its header shows the "Type 1–6 to override" hint.</summary>
    public bool IsFinalGrade => Kind == GradeSheetColumnKind.FinalGrade;

    /// <summary>True when the user may type into the column's cells (subject to each cell's own state).</summary>
    public bool IsEditable => Kind is GradeSheetColumnKind.Assessment or GradeSheetColumnKind.FinalGrade;
}
