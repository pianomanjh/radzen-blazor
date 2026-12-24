using System;
using System.Collections.Generic;
using System.Linq;

namespace Radzen.Documents.Spreadsheet;

#nullable enable

internal readonly record struct DrawingColumns(IAnchoredDrawing Drawing, int From, int? To);

public partial class Worksheet
{
    internal HashSet<ColumnSpan> GetColumnSpans()
    {
        var spans = new HashSet<ColumnSpan>();

        foreach (var range in MergedCells.Ranges)
        {
            spans.Add(new ColumnSpan(range.Start.Column, range.End.Column, ColumnOrder.KeepsFirst));
        }

        var ranges = tables.Select(table => table.Range)
            .Concat(filters.Select(filter => filter.Range))
            .Concat(ConditionalFormats.Ranges)
            .Concat(Validation.Ranges)
            .Concat(Cells.CustomTypeRanges);

        if (AutoFilter.Range is { } autoFilterRange)
        {
            ranges = ranges.Append(autoFilterRange);
        }

        foreach (var range in ranges)
        {
            spans.Add(new ColumnSpan(range.Start.Column, range.End.Column));
        }

        Workbook.CollectColumnSpans(this, spans);

        return spans;
    }

    internal int ColumnLayoutVersion { get; private set; }

    private IEnumerable<IAnchoredDrawing> Drawings => images.Concat<IAnchoredDrawing>(charts);

    internal List<DrawingColumns> GetDrawingColumns() =>
        [.. Drawings.Select(drawing => new DrawingColumns(drawing, drawing.From.Column, drawing.To?.Column))];

    private DrawingColumns MapDrawing(IAnchoredDrawing drawing, ColumnMove move)
    {
        var from = drawing.From.Column;
        var delta = (move.MapSpan(new ColumnSpan(from, GetEndColumn(drawing)))?.Start ?? from) - from;

        return new DrawingColumns(drawing, from + delta, drawing.To?.Column + delta);
    }

    private int GetEndColumn(IAnchoredDrawing drawing)
    {
        if (drawing.AnchorMode == DrawingAnchorMode.TwoCellAnchor && drawing.To is { } to)
        {
            return to.Column;
        }

        double WidthOf(int index) => Columns.IsHidden(index) ? 0 : Columns[index];

        var column = drawing.From.Column;
        var remaining = drawing.Width + drawing.From.ColumnOffset - WidthOf(column);

        while (remaining > 0 && column < ColumnCount - 1)
        {
            remaining -= WidthOf(++column);
        }

        return column;
    }

    internal void MoveColumn(ColumnMove move, int frozenColumns, List<DrawingColumns>? drawings = null) =>
        Batch(() => MoveColumnCore(move, frozenColumns, drawings));

    private void MoveColumnCore(ColumnMove move, int frozenColumns, List<DrawingColumns>? drawings)
    {
        drawings ??= [.. Drawings.Select(drawing => MapDrawing(drawing, move))];

        Workbook.SeparateSharedRules(this, move);
        ColumnLayoutVersion++;

        Cells.MoveColumn(move);
        Columns.Move(move);
        MergedCells.MoveColumn(move);

        foreach (var table in tables)
        {
            table.MoveColumn(move);
        }

        if (AutoFilter.Range is { } autoFilterRange)
        {
            AutoFilter.Range = move.MapRangeOrKeep(autoFilterRange);
        }

        var shifter = new FilterColumnShifter(column => move.Map(column));

        foreach (var filter in filters)
        {
            filter.Range = move.MapRangeOrKeep(filter.Range);
            filter.Criterion.Accept(shifter);
        }

        ConditionalFormats.Shift(range => move.MapRangeOrKeep(range));
        Validation.Shift(range => move.MapRangeOrKeep(range));

        foreach (var (drawing, from, to) in drawings)
        {
            drawing.From.Column = from;
            drawing.To?.Column = to ?? drawing.To.Column;
        }

        if (images.Count > 0)
        {
            ImagesChanged?.Invoke();
        }

        Workbook.AdjustValidationRules(this, move);

        AdjustChartReferences(move);

        Workbook.AdjustFormulas(this, move);

        OnTablesChanged();

        Selection.MoveColumn(move);

        Columns.Frozen = frozenColumns;
    }
}
