using System;
using Microsoft.AspNetCore.Components;

namespace Radzen.Blazor.Spreadsheet;

#nullable enable

/// <summary>
/// Renders a line where a dragged column will land.
/// </summary>
public partial class ColumnDropIndicator
{
    /// <summary>
    /// Gets or sets the view of the sheet whose column is dragged.
    /// </summary>
    [Parameter]
    public SheetView View { get; set; } = default!;

    /// <summary>
    /// Gets or sets the context for the virtual grid that contains the indicator.
    /// </summary>
    [Parameter]
    public IVirtualGridContext Context { get; set; } = default!;

    private int? InsertBefore { get; set; }

    internal void Show(int? insertBefore)
    {
        if (InsertBefore != insertBefore)
        {
            InsertBefore = insertBefore;
            StateHasChanged();
        }
    }

    private double GetPosition(int insertBefore)
    {
        if (insertBefore == 0)
        {
            return View.ColumnHeaderOffset;
        }

        var frozen = View.Worksheet.Columns.Frozen;
        var end = Context.GetRectangle(0, insertBefore - 1, 0, insertBefore - 1).Right;

        return insertBefore <= frozen ? end : Math.Max(end, View.GetColumnPixelRange(0, frozen - 1).End);
    }
}
