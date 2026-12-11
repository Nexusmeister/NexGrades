using System.Globalization;
using System.Windows.Data;

namespace NexGrades.App.Features.Grades;

/// <summary>
/// Builds the screen reader name of one grade sheet cell from the row's student name and the cell's displayed
/// text, so the name stays current while the value changes. Values: the student name, then the cell text.
/// </summary>
/// <param name="column">The column the cell belongs to.</param>
internal sealed class GradeSheetCellNameConverter(GradeSheetColumn column) : IMultiValueConverter
{
    /// <inheritdoc />
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        column.CellAutomationName(values.Length > 0 ? values[0] as string : null, values.Length > 1 ? values[1] as string : null);

    /// <inheritdoc />
    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
