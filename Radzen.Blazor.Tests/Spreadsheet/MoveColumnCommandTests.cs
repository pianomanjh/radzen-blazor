using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radzen.Documents.Spreadsheet;
using Xunit;

namespace Radzen.Blazor.Spreadsheet.Tests;

#nullable enable

public class MoveColumnCommandTests
{
    private static Worksheet NewSheet(int columns = 6)
    {
        var sheet = new Workbook().AddSheet("Data", 10, columns);

        for (var column = 0; column < columns; column++)
        {
            sheet.Cells[0, column].Value = ((char)('a' + column)).ToString();
        }

        return sheet;
    }

    private static string Order(Worksheet sheet) =>
        string.Concat(Enumerable.Range(0, sheet.ColumnCount).Select(column => sheet.Cells[0, column].Value));

    private static UndoRedoStack Move(Worksheet sheet, int from, int to, bool expected = true)
    {
        var stack = new UndoRedoStack(sheet);
        Assert.Equal(expected, stack.Execute(new MoveColumnCommand(sheet, from, to)));
        return stack;
    }

    [Theory]
    [InlineData(1, 4, "acdbef")]
    [InlineData(4, 1, "aebcdf")]
    [InlineData(0, 6, "bcdefa")]
    [InlineData(5, 0, "fabcde")]
    public void Move_PlacesColumnBeforeTarget_AndUndoRestores(int from, int to, string expected)
    {
        var sheet = NewSheet();

        var stack = Move(sheet, from, to);
        Assert.Equal(expected, Order(sheet));

        stack.Undo();
        Assert.Equal("abcdef", Order(sheet));

        stack.Redo();
        Assert.Equal(expected, Order(sheet));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Move_ToSamePlace_IsNotExecuted(int to)
    {
        var sheet = NewSheet();

        Assert.False(Move(sheet, 2, to, expected: false).CanUndo);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(6, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 7)]
    public void Constructor_RejectsColumnsOutsideTheSheet(int from, int to)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MoveColumnCommand(NewSheet(), from, to));
    }

    [Fact]
    public void Move_CarriesWidthHiddenAndAutoFit()
    {
        var sheet = NewSheet();
        sheet.Columns[1] = 222;
        sheet.Columns.SetAutoFit(1);
        sheet.Columns.Hide(2);

        var stack = Move(sheet, 1, 4);

        Assert.Equal(222, sheet.Columns[3]);
        Assert.True(sheet.Columns.IsAutoFit(3));
        Assert.True(sheet.Columns.IsHidden(1));
        Assert.Equal(sheet.Columns.Size, sheet.Columns[1]);

        stack.Undo();

        Assert.Equal(222, sheet.Columns[1]);
        Assert.True(sheet.Columns.IsHidden(2));
    }

    [Theory]
    [InlineData(4, 0, 2, 3)]
    [InlineData(4, 1, 2, 3)]
    [InlineData(4, 2, 2, 2)]
    [InlineData(0, 2, 2, 2)]
    [InlineData(0, 5, 2, 1)]
    [InlineData(3, 5, 2, 2)]
    public void Move_FreezesOrReleasesTheColumn(int from, int to, int frozen, int expected)
    {
        var sheet = NewSheet();
        sheet.Columns.Frozen = frozen;

        var stack = Move(sheet, from, to);
        Assert.Equal(expected, sheet.Columns.Frozen);

        stack.Undo();
        Assert.Equal(frozen, sheet.Columns.Frozen);
    }

    [Theory]
    [InlineData(0, 3, 6, 2)]
    [InlineData(2, 0, 6, 0)]
    public void Undo_KeepsALaterFreezeChange(int frozen, int from, int to, int frozenLater)
    {
        var sheet = NewSheet();
        sheet.Columns.Frozen = frozen;
        var stack = Move(sheet, from, to);
        sheet.Columns.Frozen = frozenLater;

        stack.Undo();

        Assert.Equal("abcdef", Order(sheet));
        Assert.Equal(frozenLater, sheet.Columns.Frozen);
    }

    [Fact]
    public void Move_RewritesCellReferences_InEverySheet()
    {
        var sheet = NewSheet();
        var other = sheet.Workbook.AddSheet("Other", 5, 5);
        sheet.Cells[1, 1].Value = 5;
        sheet.Cells[2, 5].Formula = "=$B2*2";
        other.Cells[0, 0].Formula = "=Data!B2+B2";

        var stack = Move(sheet, 1, 4);

        Assert.Equal("=$D2*2", sheet.Cells[2, 5].Formula);
        Assert.Equal(10d, sheet.Cells[2, 5].Value);
        Assert.Equal("=Data!D2+B2", other.Cells[0, 0].Formula);

        sheet.Cells[1, 3].Value = 7;
        Assert.Equal(14d, sheet.Cells[2, 5].Value);
        Assert.Equal(7d, other.Cells[0, 0].Value);

        stack.Undo();
        Assert.Equal("=$B2*2", sheet.Cells[2, 5].Formula);
        Assert.Equal("=Data!B2+B2", other.Cells[0, 0].Formula);
    }

    [Fact]
    public void Move_CarriesAFormulaCell()
    {
        var sheet = NewSheet();
        sheet.Cells[1, 0].Value = 3;
        sheet.Cells[1, 1].Formula = "=A2+1";

        Move(sheet, 1, 6);

        Assert.Equal("=A2+1", sheet.Cells[1, 5].Formula);
        sheet.Cells[1, 0].Value = 9;
        Assert.Equal(10d, sheet.Cells[1, 5].Value);
    }

    [Theory]
    [InlineData(0, 6, true, "=SUM(A1:C1)")]
    [InlineData(2, 4, true, "=SUM(B1:D1)")]
    [InlineData(4, 0, true, "=SUM(C1:E1)")]
    [InlineData(4, 2, false, "=SUM(B1:D1)")]
    [InlineData(2, 6, false, "=SUM(B1:D1)")]
    [InlineData(1, 0, false, "=SUM(B1:D1)")]
    public void Move_KeepsFormulaRangeWhole_OrIsRefused(int from, int to, bool allowed, string expected)
    {
        var sheet = NewSheet();
        sheet.Cells[5, 5].Formula = "=SUM(B1:D1)";

        Move(sheet, from, to, allowed);

        Assert.Equal(expected, sheet.Cells.GetPopulatedCells().Single(cell => cell.Formula is not null).Formula);
    }

    private static readonly Dictionary<string, Action<Worksheet, string>> rangeHolders = new()
    {
        { "workbook name", (sheet, range) => sheet.Workbook.DefinedNames["Area"] = range },
        { "sheet name", (sheet, range) => sheet.DefinedNames["Area"] = range },
        { "series categories", (sheet, range) => AddSeries(sheet, new ChartSeries { Categories = range }) },
        { "series values", (sheet, range) => AddSeries(sheet, new ChartSeries { Values = range }) },
        { "series name", (sheet, range) => AddSeries(sheet, new ChartSeries { Name = range }) },
        { "validation formula 1", (sheet, range) => sheet.Validation.Add(RangeRef.Parse("F5:F6"), new DataValidationRule { Type = DataValidationType.List, Formula1 = "=" + range }) },
        { "validation formula 2", (sheet, range) => sheet.Validation.Add(RangeRef.Parse("F5:F6"), new DataValidationRule { Formula2 = "=" + range }) },
    };

    public static IEnumerable<object[]> RangeHolders => rangeHolders.Keys.Select(holder => new object[] { holder });

    private static void AddSeries(Worksheet sheet, ChartSeries series)
    {
        var chart = new SheetChart();
        chart.Series.Add(series);
        sheet.AddChart(chart);
    }

    [Theory]
    [MemberData(nameof(RangeHolders))]
    public void Move_RefusesToSplitARange_WhereverItIsReferredTo(string holder)
    {
        var sheet = NewSheet();
        rangeHolders[holder](sheet, "Data!$B$1:$D$1");

        Move(sheet, 1, 5, expected: false);
        Move(sheet, 4, 2, expected: false);
        Move(sheet, 1, 4);
    }

    [Fact]
    public void Move_IgnoresWholeRowReferences()
    {
        var sheet = NewSheet();
        sheet.Cells[5, 5].Formula = "=COUNTA(1:1)";

        Move(sheet, 0, 3);

        Assert.Equal("=COUNTA(1:1)", sheet.Cells[5, 5].Formula);
        Assert.Equal(6d, sheet.Cells[5, 5].Value);
    }

    [Fact]
    public void Move_ShiftsMergedCells_AndRefusesToSplitThem()
    {
        var sheet = NewSheet();
        sheet.MergedCells.Add(RangeRef.Parse("B3:C4"));
        sheet.MergedCells.Add(RangeRef.Parse("D3:D4"));
        sheet.MergedCells.Add(RangeRef.Parse("E3:E4"));

        Move(sheet, 1, 5, expected: false);
        Move(sheet, 5, 2, expected: false);
        Move(sheet, 4, 3);

        Assert.Equal(["B3:C4", "E3:E4", "D3:D4"], sheet.MergedCells.Ranges.Select(range => range.ToString()));
        Assert.Equal("D3:D4", sheet.MergedCells.GetMergedRange(new CellRef(3, 3)).ToString());
        Assert.Equal("E3:E4", sheet.MergedCells.GetMergedRange(new CellRef(3, 4)).ToString());

        Move(sheet, 5, 0);
        Assert.Equal("C3:D4", sheet.MergedCells.GetMergedRange(new CellRef(2, 3)).ToString());
        Assert.False(sheet.MergedCells.Contains(new CellRef(2, 1)));
    }

    [Theory]
    [InlineData(1, 3, false)]
    [InlineData(3, 1, false)]
    [InlineData(2, 4, true)]
    [InlineData(3, 2, true)]
    [InlineData(5, 0, true)]
    public void Move_KeepsTheContentOfAMergedCellInItsFirstColumn(int from, int to, bool allowed)
    {
        var sheet = NewSheet();
        sheet.MergedCells.Add(RangeRef.Parse("B3:D4"));
        sheet.Cells[2, 1].Value = "title";

        Move(sheet, from, to, allowed);

        Assert.Equal("title", sheet.Cells[Assert.Single(sheet.MergedCells.Ranges).Start].Value);
    }

    [Fact]
    public void Move_ReordersTableColumns_AndRefusesToSplitTheTable()
    {
        var sheet = NewSheet();
        var table = sheet.AddTable("Sales", RangeRef.Parse("B1:D5"));
        table.Columns[0].TotalsCalculation = TotalsCalculation.Max;
        sheet.Cells[1, 1].Value = 4;
        sheet.Cells[7, 0].Formula = "=SUM(Sales[b])";

        Move(sheet, 0, 3, expected: false);
        Move(sheet, 1, 6, expected: false);
        var stack = Move(sheet, 1, 4);

        Assert.Equal(["c", "d", "b"], table.Columns.Select(column => column.Name));
        Assert.Equal(TotalsCalculation.Max, table.Columns[2].TotalsCalculation);
        Assert.Equal("B1:D5", table.Range.ToString());
        Assert.Equal(4d, sheet.Cells[7, 0].Value);

        stack.Undo();
        Assert.Equal(["b", "c", "d"], table.Columns.Select(column => column.Name));
        Assert.Equal(4d, sheet.Cells[7, 0].Value);
    }

    [Fact]
    public void Move_KeepsReferencesToColumnsOfATableWithoutHeaders()
    {
        var sheet = NewSheet();
        sheet.AddTable("Sales", RangeRef.Parse("A2:C5"), hasHeaders: false);
        sheet.Cells[1, 0].Value = 4;
        sheet.Cells[7, 5].Formula = "=SUM(Sales[Column1])";

        Move(sheet, 0, 3);

        Assert.Equal(4d, sheet.Cells[7, 5].Value);
    }

    [Theory]
    [InlineData(1, 3, false)]
    [InlineData(0, 2, false)]
    [InlineData(5, 0, true)]
    public void Move_RefusesToChangeWhichTableColumnAPositionalNameMeans(int from, int to, bool allowed)
    {
        var sheet = NewSheet();
        sheet.AddTable("Sales", RangeRef.Parse("A1:C5"));
        sheet.Cells[0, 1].Value = 2023;
        sheet.Cells[1, 1].Value = 1;
        sheet.Cells[1, 2].Value = 10;
        var total = sheet.Cells[7, 4];
        total.Formula = "=SUM(Sales[Column2])";

        Move(sheet, from, to, allowed);

        Assert.Equal(1d, total.Value);
    }

    [Fact]
    public void Move_ReordersATableWithAPositionalName_WhenNothingRefersToIt()
    {
        var sheet = NewSheet();
        sheet.AddTable("Sales", RangeRef.Parse("A1:C5"));
        sheet.Cells[0, 1].Value = 2023;
        sheet.Cells[7, 4].Formula = "=COUNTA(Sales[a])";

        Move(sheet, 1, 3);
    }

    [Fact]
    public void Move_ShiftsAWholeTable()
    {
        var sheet = NewSheet();
        var table = sheet.AddTable("Sales", RangeRef.Parse("B1:D5"));

        Move(sheet, 0, 6);

        Assert.Equal("A1:C5", table.Range.ToString());
        Assert.Equal(table.Range, table.Filter.Range);
    }

    [Theory]
    [InlineData(0, 2, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 3, false)]
    [InlineData(5, 0, true)]
    [InlineData(3, 5, true)]
    public void Move_RefusesToChangeANamedColumnRangeOfATable(int from, int to, bool allowed)
    {
        var sheet = NewSheet();
        sheet.AddTable("Sales", RangeRef.Parse("A1:E5"));
        sheet.Cells[7, 5].Formula = "=COUNTA(Sales[[a]:[c]])";

        Move(sheet, from, to, allowed);
    }

    [Fact]
    public void Move_ShiftsConditionalFormats_AndRefusesToSplitThem()
    {
        var sheet = NewSheet();
        sheet.ConditionalFormats.Add(RangeRef.Parse("B1:C5"), new GreaterThanRule { Value = 1, Format = new Format { Bold = true } });

        Move(sheet, 1, 5, expected: false);
        Move(sheet, 0, 6);

        Assert.Equal("A1:B5", Assert.Single(sheet.ConditionalFormats.Ranges).ToString());
    }

    [Fact]
    public void Move_KeepsRulesOfAdjacentColumnsApart()
    {
        var sheet = NewSheet();
        var (a, b) = (RangeRef.Parse("A1:A5"), RangeRef.Parse("B1:B5"));
        var formats = new[] { new GreaterThanRule { Value = 1 }, new GreaterThanRule { Value = 2 } };
        var validators = new[] { new NumberValidator(), new NumberValidator() };
        sheet.ConditionalFormats.Add(a, formats[0]);
        sheet.ConditionalFormats.Add(b, formats[1]);
        sheet.Validation.Add(a, validators[0]);
        sheet.Validation.Add(b, validators[1]);

        void AssertRules(int first, int second)
        {
            Assert.Same(formats[first], Assert.Single(sheet.ConditionalFormats.GetRules(a)));
            Assert.Same(formats[second], Assert.Single(sheet.ConditionalFormats.GetRules(b)));
            Assert.Same(validators[first], Assert.Single(sheet.Validation.GetValidators(a)));
            Assert.Same(validators[second], Assert.Single(sheet.Validation.GetValidators(b)));
        }

        var stack = Move(sheet, 1, 0);
        AssertRules(1, 0);

        stack.Undo();
        AssertRules(0, 1);
    }

    [Fact]
    public void Undo_RestoresTheColumn_WhenALaterFormulaRangeWouldSplit()
    {
        var sheet = NewSheet();
        var other = sheet.Workbook.AddSheet("Other", 5, 5);
        sheet.MergedCells.Add(RangeRef.Parse("E3:F4"));
        var stack = Move(sheet, 0, 4);
        other.Cells[0, 0].Formula = "=COUNTA(Data!C1:D1)";

        stack.Undo();

        Assert.Equal("abcdef", Order(sheet));
        Assert.Equal("=COUNTA(Data!C1:D1)", other.Cells[0, 0].Formula);
        Assert.Equal("E3:F4", Assert.Single(sheet.MergedCells.Ranges).ToString());
    }

    [Fact]
    public void Move_ShiftsValidation_AndItsFormula()
    {
        var sheet = NewSheet();
        var rule = new DataValidationRule { Type = DataValidationType.Custom, Formula1 = "=C1>0" };
        sheet.Validation.Add(RangeRef.Parse("B1:B5"), rule);

        Move(sheet, 1, 6);

        Assert.Equal("F1:F5", Assert.Single(sheet.Validation.Ranges).ToString());
        Assert.Equal("=B1>0", rule.Formula1);
    }

    [Theory]
    [InlineData(0, 3, false)]
    [InlineData(4, 1, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 0, true)]
    [InlineData(3, 6, true)]
    public void Move_RefusesToBreakAValidationFormulaRelativeToItsCell(int from, int to, bool allowed)
    {
        var sheet = NewSheet(8);
        sheet.Validation.Add(RangeRef.Parse("A1:B5"), new DataValidationRule { Type = DataValidationType.Custom, Formula1 = "=B1>0" });

        Move(sheet, from, to, allowed);
    }

    [Fact]
    public void Move_RewritesValidationFormulasOfOtherSheets()
    {
        var sheet = NewSheet();
        var other = sheet.Workbook.AddSheet("Other", 5, 5);
        var custom = new DataValidationRule { Type = DataValidationType.Custom, Formula1 = "=AND(Data!B1>0,B1>0)" };
        var date = new DataValidationRule { Type = DataValidationType.Date, Formula1 = "2024-01-05" };
        other.Validation.Add(RangeRef.Parse("A1:A5"), custom);
        other.Validation.Add(RangeRef.Parse("B1:B5"), date);

        var stack = Move(sheet, 1, 3);
        Assert.Equal("=AND(Data!C1>0,B1>0)", custom.Formula1);
        Assert.Equal("2024-01-05", date.Formula1);

        stack.Undo();
        Assert.Equal("=AND(Data!B1>0,B1>0)", custom.Formula1);
    }

    private static string? RuleFormula(Worksheet sheet, string range) =>
        Assert.IsType<DataValidationRule>(Assert.Single(sheet.Validation.GetValidators(RangeRef.Parse(range)))).Formula1;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Move_ChangesASharedRuleOnlyOnItsOwnSheet(bool ownSheetFirst)
    {
        var sheet = NewSheet();
        var other = sheet.Workbook.AddSheet("Other", 10, 6);
        var (moved, untouched) = ownSheetFirst ? (sheet, other) : (other, sheet);
        var rule = new DataValidationRule { Type = DataValidationType.Custom, Formula1 = "=B1>0" };

        foreach (var range in new[] { "F1:F5", "F7:F9" })
        {
            sheet.Validation.Add(RangeRef.Parse(range), rule);
            other.Validation.Add(RangeRef.Parse(range), rule);
        }

        var stack = Move(moved, 1, 3);

        foreach (var range in new[] { "F1:F5", "F7:F9" })
        {
            Assert.Equal("=C1>0", RuleFormula(moved, range));
            Assert.Equal("=B1>0", RuleFormula(untouched, range));
        }

        stack.Undo();
        Assert.Equal("=B1>0", RuleFormula(moved, "F1:F5"));
        Assert.Equal("=B1>0", RuleFormula(untouched, "F1:F5"));
    }

    [Fact]
    public void Undo_RestoresTheValidationFormulasOfOtherSheets_AfterARenameAndAnInsert()
    {
        var sheet = NewSheet();
        var first = sheet.Workbook.AddSheet("First", 10, 6);
        var second = sheet.Workbook.AddSheet("Second", 10, 6);
        var rule = new DataValidationRule { Type = DataValidationType.Custom, Formula1 = "=AND(Data!A1>0,Data!B1>0)" };
        first.Validation.Add(RangeRef.Parse("F1:F5"), rule);
        second.Validation.Add(RangeRef.Parse("F1:F5"), rule);

        var stack = Move(sheet, 1, 4);
        sheet.Name = "Sales";
        first.InsertColumn(0);
        stack.Undo();

        Assert.Equal("=AND(Sales!A1>0,Sales!B1>0)", RuleFormula(first, "G1:G5"));
        Assert.Equal("=AND(Sales!A1>0,Sales!B1>0)", RuleFormula(second, "F1:F5"));
    }

    [Fact]
    public void Move_RewritesARuleSharedByTwoSheetsOnce()
    {
        var sheet = NewSheet();
        var other = sheet.Workbook.AddSheet("Other", 5, 5);
        var rule = new DataValidationRule { Type = DataValidationType.Custom, Formula1 = "=Data!C1>0" };
        sheet.Validation.Add(RangeRef.Parse("A1:A5"), rule);
        other.Validation.Add(RangeRef.Parse("A1:A5"), rule);

        Move(sheet, 1, 4);

        Assert.Equal("=Data!B1>0", rule.Formula1);
    }

    [Theory]
    [InlineData("Other", "=Data!B1>0", 1, 4)]
    [InlineData("Other", "=Data!B1:C1>0", 4, 2)]
    [InlineData("Data", "=Other!A1>0", 0, 2)]
    public void Move_RefusesToBreakAFormulaThatIsRelativeToSeveralColumns(string owner, string formula, int from, int to)
    {
        var sheet = NewSheet();
        sheet.Workbook.AddSheet("Other", 5, 5);
        sheet.Workbook.GetSheet(owner)!.Validation.Add(RangeRef.Parse("A1:B5"), new DataValidationRule { Type = DataValidationType.Custom, Formula1 = formula });

        Move(sheet, from, to, expected: false);
    }

    [Theory]
    [InlineData("B1")]
    [InlineData("B1:C1")]
    public void Move_KeepsLiteralListValues(string value)
    {
        var sheet = NewSheet();
        var rule = new DataValidationRule { Type = DataValidationType.List, Formula1 = value };
        sheet.Validation.Add(RangeRef.Parse("F1:F5"), rule);

        Move(sheet, 1, 5);

        Assert.Equal(value, rule.Formula1);
    }

    [Fact]
    public void Move_ShiftsFilters()
    {
        var sheet = NewSheet();
        sheet.Cells[1, 1].Value = 1;
        sheet.Cells[2, 1].Value = 2;
        sheet.AutoFilter.Range = RangeRef.Parse("A1:C3");
        sheet.AutoFilter.ApplyValueFilter(1, [1d]);

        Move(sheet, 1, 0);

        var filter = Assert.Single(sheet.Filters);
        Assert.Equal(0, filter.Range.Start.Column);
        Assert.Equal(0, Assert.IsType<InListCriterion>(filter.Criterion).Column);
        Assert.Equal("A1:C3", sheet.AutoFilter.Range.ToString());
        Assert.False(sheet.Rows.IsHidden(1));
        Assert.True(sheet.Rows.IsHidden(2));
    }

    [Fact]
    public void Move_CarriesCustomCellTypes()
    {
        var sheet = NewSheet();
        sheet.Cells.SetCustomType(RangeRef.Parse("B1:B5"), "rating");

        Move(sheet, 1, 6);

        Assert.Null(sheet.Cells.GetCustomType(0, 1));
        Assert.Equal("rating", sheet.Cells.GetCustomType(0, 5));
    }

    [Fact]
    public void Move_RewritesDefinedNamesAndChartSeries()
    {
        var sheet = NewSheet();
        sheet.Workbook.DefinedNames["Rate"] = "Data!$B$2";
        var chart = new SheetChart { From = new CellAnchor { Column = 1 }, To = new CellAnchor { Column = 3 } };
        chart.Series.Add(new ChartSeries { Values = "Data!$C$2:$D$5" });
        sheet.AddChart(chart);

        Move(sheet, 2, 5, expected: false);
        var stack = Move(sheet, 1, 6);

        Assert.Equal("Data!$F$2", sheet.Workbook.DefinedNames["Rate"]);
        Assert.Equal("Data!$B$2:$C$5", chart.Series[0].Values);

        stack.Undo();
        Assert.Equal("Data!$B$2", sheet.Workbook.DefinedNames["Rate"]);
    }

    [Theory]
    [InlineData(1, 1, 1, 6, 5, 5)]
    [InlineData(1, 3, 0, 6, 0, 2)]
    [InlineData(0, 3, 0, 6, 0, 3)]
    [InlineData(1, 3, 5, 2, 1, 3)]
    [InlineData(1, 3, 1, 3, 1, 3)]
    public void Move_CarriesADrawing_OnlyWhenItsColumnsStayTogether(int start, int end, int from, int to, int expectedStart, int expectedEnd)
    {
        var sheet = NewSheet();
        var chart = new SheetChart { From = new CellAnchor { Column = start }, To = new CellAnchor { Column = end } };
        sheet.AddChart(chart);

        var stack = Move(sheet, from, to);
        Assert.Equal((expectedStart, expectedEnd), (chart.From.Column, chart.To!.Column));

        stack.Undo();
        Assert.Equal((start, end), (chart.From.Column, chart.To!.Column));
    }

    [Theory]
    [InlineData(80, 5)]
    [InlineData(250, 0)]
    public void Move_UsesTheWidthOfADrawingWithOneAnchor(double width, int expected)
    {
        var sheet = NewSheet();
        var image = new SheetImage { AnchorMode = DrawingAnchorMode.OneCellAnchor, From = new CellAnchor { Column = 0 }, Width = width, Height = 20 };
        sheet.AddImage(image);

        var stack = Move(sheet, 0, 6);
        Assert.Equal(expected, image.From.Column);

        stack.Undo();
        Assert.Equal(0, image.From.Column);
    }

    [Fact]
    public void Redo_OfARefusedMove_DropsTheLaterRedos()
    {
        var sheet = NewSheet();
        var other = sheet.Workbook.AddSheet("Other", 5, 5);
        var stack = Move(sheet, 0, 6);
        stack.Execute(new DeleteColumnsCommand(sheet, 0, 0));
        stack.Undo();
        stack.Undo();
        other.Cells[0, 0].Formula = "=COUNTA(Data!A1:B1)";

        stack.Redo();
        Assert.False(stack.CanRedo);

        stack.Redo();
        Assert.Equal("abcdef", Order(sheet));
    }

    [Fact]
    public void Undo_LeavesPositionalNamesOfATableWithoutHeaders()
    {
        var sheet = NewSheet();
        var table = sheet.AddTable("Sales", RangeRef.Parse("A2:C5"), hasHeaders: false);

        Move(sheet, 0, 3).Undo();
        sheet.InsertColumn(1);

        Assert.Equal(["Column1", "Column2", "Column3", "Column4"], table.Columns.Select(column => column.Name));
    }

    [Fact]
    public void Move_KeepsTheMovedColumnSelected()
    {
        var sheet = NewSheet();
        sheet.Selection.Select(new ColumnRef(1));

        var stack = Move(sheet, 1, 4);
        Assert.True(sheet.Selection.IsSelected(new ColumnRef(3)));
        Assert.False(sheet.Selection.IsSelected(new ColumnRef(1)));

        stack.Undo();
        Assert.True(sheet.Selection.IsSelected(new ColumnRef(1)));
    }

    [Fact]
    public void Move_RaisesOneColumnChange_AfterEverythingHasMoved()
    {
        var sheet = NewSheet();
        var orders = new List<string>();
        sheet.Columns.Changed += () => orders.Add(Order(sheet));

        Move(sheet, 0, 2);

        Assert.Equal(["bacdef"], orders);
    }

    [Fact]
    public void Move_SurvivesSavingToXlsx()
    {
        var sheet = NewSheet();
        sheet.Cells[1, 5].Formula = "=B1";
        Move(sheet, 1, 0);

        using var stream = new MemoryStream();
        sheet.Workbook.SaveToStream(stream);
        stream.Position = 0;
        var loaded = Workbook.LoadFromStream(stream).Sheets[0];

        Assert.Equal("bacdef", Order(loaded));
        Assert.Equal("=A1", loaded.Cells[1, 5].Formula);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    public void RequiredAction_NeedsBothInsertAndDelete(bool insert, bool delete, bool blocked)
    {
        var sheet = NewSheet();
        sheet.Protection = new SheetProtection { IsProtected = true, AllowInsertColumns = insert, AllowDeleteColumns = delete };

        Assert.Equal(blocked, sheet.Protection.IsActionBlocked(new MoveColumnCommand(sheet, 0, 2).RequiredAction));
    }

    [Fact]
    public void Feature_IsColumnReorder()
    {
        Assert.Equal(SpreadsheetFeature.ColumnReorder, new MoveColumnCommand(NewSheet(), 0, 2).Feature);
    }
}
