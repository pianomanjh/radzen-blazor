using System;
using System.Collections.Generic;

using Radzen.Documents.Spreadsheet;
namespace Radzen.Blazor.Spreadsheet;

#nullable enable

/// <summary>
/// Undoable command that moves a column to another position. References to the column follow it.
/// The command does not execute when the column would stay in place, or when the move would split a
/// merged cell, table, filter, validation, conditional format, custom cell type, or a range that a
/// formula, defined name or chart refers to. It also does not execute when the move would change what a
/// table column reference or a custom validation formula means, or the first column of a merged cell.
/// </summary>
/// <remarks>
/// A column dropped among the frozen columns becomes frozen, and one dropped after them is released.
/// At the boundary (<see cref="To"/> equals the number of frozen columns) the column keeps its state.
/// </remarks>
public sealed class MoveColumnCommand : ICommand, IProtectedCommand
{
    private readonly Worksheet sheet;
    private readonly ColumnMove move;
    private readonly int layoutVersion;
    private int frozenBefore;
    private int frozenAfter;
    private List<DrawingColumns> drawings = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="MoveColumnCommand"/> class.
    /// </summary>
    /// <param name="sheet">The worksheet to modify.</param>
    /// <param name="from">The 0-based index of the column to move.</param>
    /// <param name="to">The 0-based index of the column to insert it before. Pass the column count to move it to the end.</param>
    public MoveColumnCommand(Worksheet sheet, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, sheet.ColumnCount);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(to, sheet.ColumnCount);

        this.sheet = sheet;
        move = new ColumnMove(from, to);
        layoutVersion = sheet.ColumnLayoutVersion;
    }

    internal bool IsCurrent(Worksheet? activeSheet) => activeSheet == sheet && layoutVersion == sheet.ColumnLayoutVersion;

    /// <summary>
    /// Gets the index of the column to move.
    /// </summary>
    public int From => move.From;

    /// <summary>
    /// Gets the index, before the move, of the column it is inserted before.
    /// </summary>
    public int To => move.InsertBefore;

    /// <inheritdoc/>
    public SpreadsheetFeature? Feature => SpreadsheetFeature.ColumnReorder;

    /// <summary>
    /// Gets the sheet action this command requires. A move needs permission both to insert and to delete
    /// columns, so this returns the one that sheet protection blocks, if any.
    /// </summary>
    public SheetAction RequiredAction => GetRequiredAction(sheet.Protection);

    internal static SheetAction GetRequiredAction(SheetProtection protection) =>
        protection.IsActionBlocked(SheetAction.InsertColumns) ? SheetAction.InsertColumns : SheetAction.DeleteColumns;

    /// <inheritdoc/>
    public bool Execute()
    {
        if (move.Target == move.From || !move.Preserves(sheet.GetColumnSpans()))
        {
            return false;
        }

        frozenBefore = sheet.Columns.Frozen;
        frozenAfter = move.MapFrozen(frozenBefore);
        drawings = sheet.GetDrawingColumns();
        sheet.MoveColumn(move, frozenAfter);

        return true;
    }

    /// <inheritdoc/>
    public void Unexecute()
    {
        var frozen = sheet.Columns.Frozen;

        sheet.MoveColumn(move.Inverse, frozen == frozenAfter ? frozenBefore : frozen, drawings);
    }
}
