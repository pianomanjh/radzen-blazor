using System;
using System.Collections.Generic;
using System.Linq;

namespace Radzen.Documents.Spreadsheet;

#nullable enable

internal enum ColumnOrder
{
    Any,
    KeepsFirst,
    Fixed
}

internal readonly record struct ColumnSpan(int Start, int End, ColumnOrder Order = ColumnOrder.Any)
{
    public bool Contains(int column) => column >= Start && column <= End;
}

internal readonly record struct ColumnMove(int From, int InsertBefore) : IReferenceShift
{
    public int Target => InsertBefore > From ? InsertBefore - 1 : InsertBefore;

    public ColumnMove Inverse => new(Target, Target < From ? From + 1 : From);

    public int Map(int column)
    {
        if (column == From)
        {
            return Target;
        }

        if (column > From && column <= Target)
        {
            return column - 1;
        }

        return column < From && column >= Target ? column + 1 : column;
    }

    public ColumnSpan? MapSpan(ColumnSpan span)
    {
        if (span.Start != span.End && span.Contains(From))
        {
            var keepsOrder = span.Order switch
            {
                ColumnOrder.Fixed => false,
                ColumnOrder.KeepsFirst => From != span.Start && Target != span.Start,
                _ => true
            };

            return keepsOrder && span.Contains(Target) ? span : null;
        }

        var moved = span with { Start = Map(span.Start), End = Map(span.End) };

        return moved.End - moved.Start == span.End - span.Start ? moved : null;
    }

    public RangeRef MapRangeOrKeep(RangeRef range) => MapSpan(new ColumnSpan(range.Start.Column, range.End.Column)) is { } span
        ? new RangeRef(new CellRef(range.Start.Row, span.Start), new CellRef(range.End.Row, span.End))
        : range;

    public bool Preserves(IEnumerable<ColumnSpan> spans)
    {
        var move = this;

        return spans.All(span => move.MapSpan(span) is not null);
    }

    public int MapFrozen(int frozen)
    {
        var wasFrozen = From < frozen;
        var isFrozen = InsertBefore < frozen || (InsertBefore == frozen && wasFrozen);

        return frozen + (isFrozen ? 1 : 0) - (wasFrozen ? 1 : 0);
    }

    private CellRef Move(CellRef address, int column) => new(address.Row, column) { Worksheet = address.Worksheet };

    public CellRef AdjustCell(FormulaToken token) => Move(token.Address, Map(token.Address.Column));

    public (CellRef Start, CellRef End)? AdjustRange(FormulaToken start, FormulaToken end, RangeKind kind)
    {
        if (kind == RangeKind.Rows)
        {
            return (start.Address, end.Address);
        }

        var isReversed = start.Address.Column > end.Address.Column;
        var (low, high) = isReversed ? (end.Address, start.Address) : (start.Address, end.Address);

        if (MapSpan(new ColumnSpan(low.Column, high.Column)) is not { } span)
        {
            return (start.Address, end.Address);
        }

        return isReversed
            ? (Move(start.Address, span.End), Move(end.Address, span.Start))
            : (Move(start.Address, span.Start), Move(end.Address, span.End));
    }
}
