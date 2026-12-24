using System.Collections.Generic;
using System.Threading.Tasks;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Radzen.Documents.Spreadsheet;
using Xunit;

namespace Radzen.Blazor.Spreadsheet.Tests;

#nullable enable

public class ColumnReorderTests : TestContext
{
    private const string Reorderable = ".rz-spreadsheet-column-reorderable";
    private const string Indicator = ".rz-spreadsheet-column-drop-indicator";

    private readonly Workbook workbook = new();
    private readonly Worksheet sheet;
    private readonly List<SpreadsheetChangeEventArgs> changes = [];

    public ColumnReorderTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<VirtualRegion>("Radzen.createVirtualItemContainer", _ => true)
            .SetResult(new VirtualRegion { Width = 800, Height = 600, ScrollWidth = 800, ScrollHeight = 600 });
        Services.AddRadzenComponents();

        sheet = workbook.AddSheet("Data", 10, 5);

        for (var column = 0; column < 5; column++)
        {
            sheet.Cells[0, column].Value = $"Header {column}";
        }
    }

    private IRenderedComponent<RadzenSpreadsheet> Render(System.Action<ComponentParameterCollectionBuilder<RadzenSpreadsheet>>? configure = null) =>
        RenderComponent<RadzenSpreadsheet>(parameters =>
        {
            parameters.Add(p => p.Workbook, workbook);
            parameters.Add(p => p.AllowColumnReorder, true);
            parameters.Add(p => p.Change, EventCallback.Factory.Create<SpreadsheetChangeEventArgs>(this, changes.Add));
            configure?.Invoke(parameters);
        });

    private static Task Press(IRenderedComponent<RadzenSpreadsheet> component, int column) =>
        component.InvokeAsync(() => component.Instance.OnColumnPointerDownAsync(new CellEventArgs { Column = column, Pointer = new PointerEventArgs() }));

    private static async Task Drag(IRenderedComponent<RadzenSpreadsheet> component, int column, int to)
    {
        await Press(component, column);
        await component.InvokeAsync(() => component.Instance.OnColumnDragOver(column, to));
    }

    private static async Task Drop(IRenderedComponent<RadzenSpreadsheet> component, int column, int to)
    {
        await Press(component, column);
        await component.InvokeAsync(() => component.Instance.OnColumnDropAsync(column, to));
    }

    [Fact]
    public async Task Reorder_IsOffByDefault()
    {
        var component = RenderComponent<RadzenSpreadsheet>(parameters => parameters.Add(p => p.Workbook, workbook));

        Assert.Empty(component.FindAll(Reorderable));
        Assert.False(await component.InvokeAsync(() => component.Instance.ExecuteAsync(new MoveColumnCommand(sheet, 0, 2))));

        await Drop(component, 0, 2);
        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
    }

    [Fact]
    public async Task Drop_MovesTheColumn_WhenEditingIsNotAllowed()
    {
        var component = Render(parameters => parameters.Add(p => p.AllowEditing, false));
        Assert.Equal(5, component.FindAll(Reorderable).Count);

        await Drop(component, 0, 2);

        Assert.Equal("Header 0", sheet.Cells[0, 1].Value);
        Assert.Equal("Header 1", component.Find(".rz-spreadsheet-cell[data-row='0'][data-column='0']").TextContent.Trim());

        var command = Assert.IsType<MoveColumnCommand>(Assert.Single(changes).Command);
        Assert.Equal((0, 2), (command.From, command.To));

        await component.InvokeAsync(component.Instance.Undo);
        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
    }

    [Fact]
    public async Task Drop_CanBeVetoed()
    {
        var component = Render(parameters => parameters.Add(p => p.CommandExecuting,
            EventCallback.Factory.Create<SpreadsheetCommandEventArgs>(this, args => args.PreventDefault())));

        await Drop(component, 0, 2);

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
        Assert.Empty(changes);
    }

    [Fact]
    public async Task ReadOnly_AndSheetProtection_BlockReorder()
    {
        var component = Render(parameters => parameters.Add(p => p.ReadOnly, true));
        Assert.Empty(component.FindAll(Reorderable));

        sheet.Protection.IsProtected = true;
        component.SetParametersAndRender(parameters => parameters.Add(p => p.ReadOnly, false));
        Assert.Empty(component.FindAll(Reorderable));

        await Drop(component, 0, 2);
        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
    }

    [Fact]
    public async Task DragOver_ShowsWhereTheColumnLands()
    {
        var component = Render();

        await Drag(component, 0, 3);
        Assert.Contains("inset-inline-start: 400px", component.Find(Indicator).GetAttribute("style"));

        await Drag(component, 3, 0);
        Assert.Contains("inset-inline-start: 100px", component.Find(Indicator).GetAttribute("style"));

        await component.InvokeAsync(component.Instance.OnColumnDragEnd);
        Assert.Empty(component.FindAll(Indicator));
    }

    [Fact]
    public async Task DragOver_ShowsTheFrozenBoundary_WhenTheSheetIsScrolled()
    {
        sheet.Columns.Frozen = 1;
        var component = Render();
        var grid = component.FindComponent<VirtualGrid>();
        await component.InvokeAsync(() => grid.Instance.OnScroll(150, 0));

        await Drag(component, 3, 1);
        Assert.Contains("inset-inline-start: 200px", component.Find(Indicator).GetAttribute("style"));

        await Drag(component, 3, 2);
        Assert.Contains("inset-inline-start: 200px", component.Find(Indicator).GetAttribute("style"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task DragOver_ShowsNothing_WhereADropDoesNothing(int to)
    {
        sheet.MergedCells.Add(RangeRef.Parse("C2:D2"));
        var component = Render(parameters => parameters.Add(p => p.CommandExecuting,
            EventCallback.Factory.Create<SpreadsheetCommandEventArgs>(this, _ => Assert.Fail("A refused drop must not run a command."))));

        await Drag(component, 1, to);
        Assert.Empty(component.FindAll(Indicator));

        await Drop(component, 1, to);
        Assert.Equal("Header 1", sheet.Cells[0, 1].Value);
    }

    [Fact]
    public async Task Drop_IsIgnored_WhileAnEditIsNotAccepted()
    {
        var component = Render();
        await Press(component, 0);
        await component.InvokeAsync(() => component.Instance.OnCellDoubleClickAsync(new CellEventArgs { Row = 0, Column = 0, Pointer = new PointerEventArgs() }));

        await component.InvokeAsync(() => component.Instance.OnColumnDropAsync(0, 3));

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
        Assert.Empty(changes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Drop_IsIgnored_WhenTheActiveSheetChangedAfterThePress(bool dragOverFirst)
    {
        var other = workbook.AddSheet("Other", 10, 5);
        other.Cells[0, 0].Value = "Other 0";
        var component = Render();
        await Press(component, 0);

        if (dragOverFirst)
        {
            await component.InvokeAsync(() => component.Instance.OnColumnDragOver(0, 3));
        }

        component.SetParametersAndRender(parameters => parameters.Add(p => p.SelectedSheetIndex, 1));
        await component.InvokeAsync(() => component.Instance.OnColumnDragOver(0, 3));
        Assert.Empty(component.FindAll(Indicator));

        await component.InvokeAsync(() => component.Instance.OnColumnDropAsync(0, 3));

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
        Assert.Equal("Other 0", other.Cells[0, 0].Value);
    }

    [Fact]
    public async Task Drop_IsIgnored_WhenTheWorkbookWasReplacedAfterThePress()
    {
        var replacement = new Workbook();
        replacement.AddSheet("Other", 10, 5);
        var component = Render();
        await Press(component, 0);
        await component.InvokeAsync(() => component.Instance.OnColumnDragOver(0, 3));

        component.SetParametersAndRender(parameters => parameters.Add(p => p.Workbook, replacement));
        Assert.Empty(component.FindAll(Indicator));

        component.SetParametersAndRender(parameters => parameters.Add(p => p.Workbook, workbook));
        await component.InvokeAsync(() => component.Instance.OnColumnDropAsync(0, 3));

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
    }

    [Fact]
    public async Task Drop_IsIgnored_WhenTheColumnsChangedAfterThePress()
    {
        var component = Render();
        await component.InvokeAsync(() => component.Instance.ExecuteAsync(new DeleteColumnsCommand(sheet, 0, 0)));
        await Press(component, 0);
        await component.InvokeAsync(component.Instance.Undo);

        await component.InvokeAsync(() => component.Instance.OnColumnDropAsync(0, 3));

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
    }

    [Fact]
    public async Task Drop_MovesTheColumn_WhenTheCommandExecutingHandlerAllowsIt()
    {
        var component = Render(parameters => parameters.Add(p => p.CommandExecuting,
            EventCallback.Factory.Create<SpreadsheetCommandEventArgs>(this, _ => { })));

        await Drop(component, 0, 3);

        Assert.Equal("Header 0", sheet.Cells[0, 2].Value);
    }

    [Fact]
    public async Task Drop_IsIgnored_WhenTheCommandExecutingHandlerChangesTheColumns()
    {
        var component = Render(parameters => parameters.Add(p => p.CommandExecuting,
            EventCallback.Factory.Create<SpreadsheetCommandEventArgs>(this, _ => sheet.InsertColumn(0))));

        await Drop(component, 0, 3);

        Assert.Equal("Header 0", sheet.Cells[0, 1].Value);
        Assert.Equal("Header 1", sheet.Cells[0, 2].Value);
        Assert.Empty(changes);
    }

    [Fact]
    public async Task Execute_RefusesAMoveOfASheetThatIsNotActive()
    {
        workbook.AddSheet("Other", 10, 5);
        var component = Render();
        var command = new MoveColumnCommand(sheet, 0, 3);
        sheet.Protection.IsProtected = true;
        component.SetParametersAndRender(parameters => parameters.Add(p => p.SelectedSheetIndex, 1));

        Assert.False(await component.InvokeAsync(() => component.Instance.ExecuteAsync(command)));

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
        Assert.False(component.Instance.CanUndo);
    }

    [Fact]
    public async Task Execute_RefusesAMoveThatIsOlderThanAColumnChange()
    {
        var component = Render();
        var command = new MoveColumnCommand(sheet, 0, 3);
        await component.InvokeAsync(() => sheet.InsertColumn(0));

        Assert.False(await component.InvokeAsync(() => component.Instance.ExecuteAsync(command)));
        Assert.Equal("Header 0", sheet.Cells[0, 1].Value);
    }

    [Theory]
    [InlineData("protection")]
    [InlineData(nameof(RadzenSpreadsheet.ReadOnly))]
    [InlineData(nameof(RadzenSpreadsheet.AllowColumnReorder))]
    public async Task Drop_IsIgnored_WhenTheCommandExecutingHandlerRemovesPermission(string permission)
    {
        IRenderedComponent<RadzenSpreadsheet>? component = null;
        component = Render(parameters => parameters.Add(p => p.CommandExecuting,
            EventCallback.Factory.Create<SpreadsheetCommandEventArgs>(this, _ =>
            {
                switch (permission)
                {
                    case nameof(RadzenSpreadsheet.ReadOnly):
                        component!.SetParametersAndRender(update => update.Add(p => p.ReadOnly, true));
                        break;
                    case nameof(RadzenSpreadsheet.AllowColumnReorder):
                        component!.SetParametersAndRender(update => update.Add(p => p.AllowColumnReorder, false));
                        break;
                    default:
                        sheet.Protection.IsProtected = true;
                        break;
                }
            })));

        await Drop(component, 0, 3);

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
        Assert.Empty(changes);
    }

    [Fact]
    public async Task Drop_IsIgnored_WhenTheCommandExecutingHandlerChangesTheSheet()
    {
        workbook.AddSheet("Other", 10, 5);
        IRenderedComponent<RadzenSpreadsheet>? component = null;
        component = Render(parameters => parameters.Add(p => p.CommandExecuting,
            EventCallback.Factory.Create<SpreadsheetCommandEventArgs>(this, _ =>
                component!.SetParametersAndRender(update => update.Add(p => p.SelectedSheetIndex, 1)))));

        await Drop(component, 0, 3);

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
        Assert.False(component.Instance.CanUndo);
    }

    [Fact]
    public async Task Press_DoesNotStartADrag_WhileReorderIsOff()
    {
        var component = Render();
        component.SetParametersAndRender(parameters => parameters.Add(p => p.AllowColumnReorder, false));
        Assert.Empty(component.FindAll(Reorderable));
        await Press(component, 0);

        component.SetParametersAndRender(parameters => parameters.Add(p => p.AllowColumnReorder, true));
        await component.InvokeAsync(() => component.Instance.OnColumnDropAsync(0, 3));

        Assert.Equal("Header 0", sheet.Cells[0, 0].Value);
    }

    [Fact]
    public async Task Drop_RemovesTheIndicator_AndKeepsTheColumnSelected()
    {
        var component = Render();
        await Drag(component, 0, 3);
        await component.InvokeAsync(() => component.Instance.OnColumnDropAsync(0, 3));

        Assert.Empty(component.FindAll(Indicator));
        Assert.Equal("2", component.Find(".rz-spreadsheet-header-selected.rz-spreadsheet-column-header").GetAttribute("data-column"));
    }
}
