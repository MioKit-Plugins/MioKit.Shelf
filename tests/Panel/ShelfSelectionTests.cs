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
    public void IdenticalFileNamesExposeDifferentSourceFoldersAndFullPath()
    {
        using var vm = Create();
        vm.Board.Clear();
        vm.Board.Add([
            ShelfItem.FromPath(@"C:\Projects\客户甲\归档\合同\方案.pdf"),
            ShelfItem.FromPath(@"C:\Projects\客户乙\归档\合同\方案.pdf"),
            ShelfItem.FromPath(@"D:\Downloads\收件箱\方案.pdf"),
            ShelfItem.FromPath(@"D:\Downloads\Very long project title\素材\插图.png", isImage: true)
        ]);

        Assert.Contains("客户甲", vm.Rows[0].Detail);
        Assert.Contains("客户乙", vm.Rows[1].Detail);
        Assert.Contains("收件箱", vm.Rows[2].Detail);
        Assert.EndsWith("素材", vm.Rows[3].Detail);
        Assert.All(vm.Rows, row => Assert.Equal(row.Item.Path, row.DetailTip));
        var labels = vm.Rows.ToDictionary(row => row.Item.Id, row => row.Detail);
        vm.Move(vm.Rows[2], vm.Rows[0]);
        Assert.All(vm.Rows, row => Assert.Equal(labels[row.Item.Id], row.Detail));
    }

    [Fact]
    public void CachedImagesTakenInTheSameSecondHaveStableShortLabels()
    {
        using var vm = Create();
        var first = new ShelfItem(Guid.Parse("df901c2c-4fea-42a3-a695-547ae13a2523"), ShelfKind.Image,
            @"C:\cache\Screenshot-20261212-200431-e16da97546a54d91a56ffde056700e9d.png", null, true);
        var second = new ShelfItem(Guid.Parse("ac188e16-8319-4fc7-8d52-9fcb34922510"), ShelfKind.Image,
            @"C:\cache\Screenshot-20261212-200431-aa178049739c4452bad8d2333099a978.png", null, true);
        vm.Board.Add([first, second]);
        vm.ShowFilter(ShelfFilter.Images);
        Assert.Equal(ShelfFilter.Images, vm.CurrentFilter);
        Assert.Equal("截图 20:04:31 · df901", vm.Rows[^2].Title);
        Assert.Equal("截图 20:04:31 · ac188", vm.Rows[^1].Title);
        Assert.Contains("12 月 12 日", vm.Rows[^1].Detail);
        Assert.EndsWith("(1)", vm.Rows[^2].ListTitle);
        Assert.EndsWith("(2)", vm.Rows[^1].ListTitle);
        Assert.DoesNotContain("ac188", vm.Rows[^1].ListTitle);
        var label = vm.Rows[^1].ListTitle;
        vm.Move(vm.Rows[^1], vm.Rows[^2]);
        vm.ShowFilter(ShelfFilter.Text);
        vm.ShowFilter(ShelfFilter.Images);
        Assert.Equal(label, vm.Rows[^2].ListTitle);
        vm.Move(vm.Rows[^2], vm.Rows[^1]);
        Assert.DoesNotContain("cache", vm.Rows[^1].DetailTip);
        vm.Refresh();
        Assert.Equal("截图 20:04:31 · ac188", vm.Rows[^1].Title);
    }

    [Fact]
    public void ListUsesSecondNonBlankLineButLeavesOriginalTextAndPathsIntact()
    {
        const string text = "  原始标题\n\n  下一行\r\n最后一行";
        var row = new ShelfRow(ShelfItem.FromText(text), 1);
        Assert.Equal("原始标题", row.ListTitle);
        Assert.Equal("下一行", row.ListDetail);
        Assert.Equal(text, row.Item.Text);
        var file = new ShelfRow(ShelfItem.FromPath(@"D:\项目\常用清单.csv"), 1);
        Assert.StartsWith("CSV", file.ListDetail);
        Assert.Equal(file.Item.Path, file.DetailTip);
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
