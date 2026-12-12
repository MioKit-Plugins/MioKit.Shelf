using MioKit.Shelf.Domain;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Tests.Panel;

public sealed class ShelfSelectionTests
{
    private static ShelfPanelViewModel Create()
    {
        var session = new ShelfSession();
        session.Current.Add([
            ShelfItem.FromText("说明"),
            ShelfItem.FromPath(@"C:\Docs\trace.log"),
            ShelfItem.FromText("  尾行   "),
            ShelfItem.FromImage(@"C:\Downloads\screen.png", false)
        ]);
        return new(session, new ShelfTransfer(Path.GetTempPath()));
    }

    [Fact]
    public void MultiSelectionUsesBoardOrderAndPreservesOriginalText()
    {
        using var vm = Create();
        vm.Select(vm.Rows[2]);
        vm.Select(vm.Rows[0], toggle: true);
        vm.Select(vm.Rows[3], toggle: true);
        Assert.Equal($"说明{Environment.NewLine}  尾行   ", vm.Plan().MergedText);
        Assert.True(vm.Plan().IsMixed);
        Assert.Single(vm.Plan().Attachments);
        Assert.True(vm.Move(vm.Rows[0], vm.Rows[2]));
        Assert.Equal($"  尾行   {Environment.NewLine}说明", vm.Plan().MergedText);
        Assert.Equal(3, vm.SelectedCount);
    }

    [Fact]
    public void RangeSelectAndFilteringNeverIncludeHiddenRows()
    {
        using var vm = Create();
        vm.Select(vm.Rows[2]);
        vm.Select(vm.Rows[0], range: true);
        Assert.Equal(3, vm.SelectedCount);
        vm.Navigate(1, range: true);
        Assert.Equal(2, vm.SelectedCount);
        vm.ShowFilter(ShelfFilter.Text);
        Assert.Empty(vm.Plan().Items);
        vm.SelectAll();
        Assert.Equal(2, vm.Plan().Texts.Count);
        Assert.Empty(vm.Plan().Attachments);
        vm.Remove();
        Assert.True(vm.IsEmpty);
        Assert.Equal(2, vm.Board.Items.Count);
        vm.Undo();
        Assert.Equal(4, vm.Board.Items.Count);
    }

    [Fact]
    public void IncomingOtherTypeResetsFilterAndRepeatedPathHighlightsExistingItem()
    {
        using var vm = Create();
        vm.ShowFilter(ShelfFilter.Images);
        var result = vm.Board.Add([ShelfItem.FromPath(@"C:\Docs\trace.log")]);
        vm.ShowAdded(result);
        Assert.False(vm.IsFiltered);
        Assert.Equal("trace.log", vm.Single?.Title);
        Assert.Contains("已有 1 项", vm.Status);
        vm.ShowAdded(vm.Board.Add([ShelfItem.FromText("一段新文字")]));
        Assert.Equal("一段新文字", vm.Single?.Title);
        Assert.Contains("已暂存 1 项", vm.Status);
    }

    [Fact]
    public void MissingFilesAreOnlyExcludedOnExplicitRequest()
    {
        using var vm = Create();
        vm.SelectAll();
        vm.MarkMissing([vm.Rows[1].Item], reset: true);
        Assert.True(vm.CanExclude);
        Assert.Equal(4, vm.Plan().Items.Count);
        vm.ExcludeMissingCommand.Execute(null);
        Assert.False(vm.CanExclude);
        Assert.Equal(3, vm.SelectedCount);
        Assert.Equal(4, vm.Rows.Count);
        Assert.True(vm.Rows[1].Unavailable);
    }

    [Fact]
    public void GroupFromFilteredViewAndSwitchingBoardsUseDistinctSelections()
    {
        using var vm = Create();
        var first = vm.Board;
        vm.SelectAll();
        vm.GroupCommand.Execute(null);
        vm.ShowFilter(ShelfFilter.Files);
        vm.SelectGroup(vm.Rows[0]);
        Assert.Equal(4, vm.SelectedCount);
        Assert.True(vm.CanUngroup);
        vm.UngroupCommand.Execute(null);
        Assert.False(vm.CanUngroup);
        vm.SetBoardName("任务", true);
        Assert.True(vm.IsEmpty);
        Assert.False(vm.HasSelection);
        vm.SelectedBoard = first;
        Assert.Equal(4, vm.Rows.Count);
        Assert.False(vm.HasSelection);
    }
}
