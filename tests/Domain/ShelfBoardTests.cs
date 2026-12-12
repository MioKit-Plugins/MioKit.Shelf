using System;
using System.Collections.Generic;
using System.Linq;
using MioKit.Shelf.Domain;
using Xunit;

namespace MioKit.Shelf.Tests.Domain;

public sealed class ShelfBoardTests
{
    private readonly ShelfBoard _board = new ShelfSession().Current;

    [Fact]
    public void Add_DeduplicatesFullPathWithoutTouchingDiskOrReorderingItems()
    {
        var first = ShelfItem.FromPath(@"D:\one\report.pdf");
        var second = ShelfItem.FromPath(@"D:\two\report.pdf");
        var folder = ShelfItem.FromPath(@"D:\one\", isDirectory: true);
        var batch = _board.Add([
            first, second, ShelfItem.FromPath(@"d:/ONE/other/../report.pdf"), folder,
            ShelfItem.FromPath(@"d:\One", isDirectory: true)
        ]);
        Assert.Equal(new[] { first, second, folder }, batch.Added);
        Assert.Equal(new[] { first, folder }, batch.Duplicates);
        Assert.Equal("report.pdf", second.DisplayName);
        Assert.Equal("one", folder.DisplayName);

        var repeated = _board.Add([first]);
        Assert.Empty(repeated.Added);
        Assert.Equal(first, Assert.Single(repeated.Duplicates));
        Assert.Equal(batch.Added, _board.Items);
    }

    [Fact]
    public void Add_RepeatingTextAndPathLookingTextAreIntentional()
    {
        var text = ShelfItem.FromText(@"D:\one\report.pdf");
        _board.Add([text, text, ShelfItem.FromPath(text.Text!)]);
        var texts = _board.Visible(ShelfFilter.Text);
        Assert.Equal(2, texts.Count);
        Assert.NotEqual(texts[0].Id, texts[1].Id);
        Assert.All(texts, item => Assert.Null(item.Path));
        Assert.Single(_board.Visible(ShelfFilter.Files));
    }

    [Fact]
    public void Add_EnumerationFailureDoesNotPartiallyAppend()
    {
        static IEnumerable<ShelfItem> FailingBatch()
        {
            yield return ShelfItem.FromText("first");
            throw new InvalidOperationException();
        }

        Assert.Throws<InvalidOperationException>(() => _board.Add(FailingBatch()));
        Assert.Empty(_board.Items);
    }

    [Fact]
    public void Filters_DeleteAndSelectionRemainSeparate()
    {
        var folder = ShelfItem.FromPath(@"D:\Shared\", isDirectory: true);
        var file = ShelfItem.FromPath(@"D:\Shared\data.csv");
        var jpg = ShelfItem.FromPath(@"D:\Shared\photo.jpg", isImage: true);
        var screenshot = ShelfItem.FromImage(@"D:\Cache\shot.png");
        var text = ShelfItem.FromText("caption");
        _board.Add([folder, jpg, text, file, screenshot]);
        Assert.Equal(new[] { folder, file }, _board.Visible(ShelfFilter.Files));
        Assert.Equal(new[] { jpg, screenshot }, _board.Visible(ShelfFilter.Images));
        Assert.False(jpg.IsCached);
        Assert.True(screenshot.IsCached);
        Assert.Equal("shot.png", screenshot.DisplayName);
        Assert.True(_board.Remove(_board.Visible(ShelfFilter.Images).Select(i => i.Id)));
        Assert.Equal(new[] { folder, text, file }, _board.Visible(ShelfFilter.All));
        Assert.True(_board.Undo());
        Assert.Equal(new[] { folder, jpg, text, file, screenshot }, _board.Items);
    }

    [Fact]
    public void Plan_PreservesBoardOrderAndSeparatesAttachmentsEvenAfterEdits()
    {
        var first = ShelfItem.FromText("  first\r\n    indent  ");
        var second = ShelfItem.FromText("second");
        var screenshot = ShelfItem.FromImage(@"D:\cache\one.png");
        var log = ShelfItem.FromPath(@"D:\source\log.txt");
        _board.Add([first, screenshot, log, second]);
        Assert.True(_board.Move(second.Id, 0));
        var plan = _board.Plan([log.Id, first.Id, second.Id, screenshot.Id, first.Id, Guid.NewGuid()]);
        Assert.True(plan.IsMixed);
        Assert.Equal(new[] { second, first, screenshot, log }, plan.Items);
        Assert.Equal(new[] { screenshot, log }, plan.Attachments);
        Assert.Equal(new[] { second, first }, plan.Texts);

        Assert.False(_board.Edit(log.Id, "do not edit source"));
        Assert.True(_board.Edit(first.Id, "replacement"));
        Assert.True(_board.Move(second.Id, 3));
        Assert.Equal("second" + Environment.NewLine + first.Text, plan.MergedText);
        Assert.Equal("replacement" + Environment.NewLine + "second", _board.Plan([second.Id, first.Id]).MergedText);
        Assert.Equal(4, _board.Items.Count);
        Assert.Empty(_board.Plan([]).Items);
    }

    [Fact]
    public void Titles_DontSplitSurrogatePairOrAlterSourceText()
    {
        var prefix = new string('a', 79);
        var text = ShelfItem.FromText(prefix + "📂");
        Assert.Equal(prefix + "…", text.DisplayName);
        Assert.Equal(prefix + "📂", text.Text);
        Assert.Equal("line", ShelfItem.FromText("\n  line\r\n next").DisplayName);
        Assert.Equal(@"D:\", ShelfItem.FromPath(@"D:\", isDirectory: true).DisplayName);
    }

    [Fact]
    public void RegroupAndSplit_DoNotReorderOrLeaveSingleMemberGroups()
    {
        var result = _board.Add([ShelfItem.FromText("a"), ShelfItem.FromText("b")], group: true);
        var a = result.Added[0];
        var b = result.Added[1];
        Assert.NotNull(a.GroupId);
        Assert.Equal(a.GroupId, b.GroupId);
        var c = Assert.Single(_board.Add([ShelfItem.FromText("c")], group: true).Added);
        Assert.Null(c.GroupId);
        Assert.True(_board.Group([c.Id, a.Id]));
        Assert.Null(_board.Items[1].GroupId);
        var newGroup = _board.Items[0].GroupId;
        Assert.NotNull(newGroup);
        Assert.NotEqual(a.GroupId, newGroup);
        Assert.Equal(newGroup, _board.Items[2].GroupId);
        Assert.True(_board.Ungroup(newGroup.Value));
        Assert.All(_board.Items, item => Assert.Null(item.GroupId));
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, _board.Items.Select(item => item.Id));
    }

    [Fact]
    public void Undo_RestoresGroupAndOriginalOrderButKeepsLaterEditsAndAdds()
    {
        _board.Add([ShelfItem.FromText("a"), ShelfItem.FromText("b")], group: true);
        var a = _board.Items[0];
        var b = _board.Items[1];
        Assert.True(_board.Remove([a.Id]));
        Assert.Null(Assert.Single(_board.Items).GroupId);
        Assert.True(_board.Edit(b.Id, "B"));
        _board.Add([ShelfItem.FromText("new")]);
        Assert.True(_board.Clear());
        _board.Add([ShelfItem.FromText("later")]);

        Assert.True(_board.Undo());
        Assert.True(_board.Undo());
        Assert.False(_board.Undo());
        Assert.Equal(new[] { "a", "B", "new", "later" }, _board.Items.Select(i => i.Text));
        Assert.Equal(a.GroupId, _board.Items[0].GroupId);
        Assert.Equal(a.GroupId, _board.Items[1].GroupId);
        Assert.False(_board.CanUndo);
    }

    [Fact]
    public void Undo_CanRestoreTextEvenWhenSameSnapshotWasReused()
    {
        var text = ShelfItem.FromText("twice");
        _board.Add([text]);
        _board.Clear();
        _board.Add([text]);
        Assert.True(_board.Undo());
        Assert.Equal(2, _board.Items.Count);
        Assert.NotEqual(_board.Items[0].Id, _board.Items[1].Id);
    }

    [Fact]
    public void Undo_CannotDuplicateAPathAddedAgain()
    {
        var image = ShelfItem.FromImage(@"D:\source\img.jpg", false);
        _board.Add([image]);
        _board.Clear();
        var newer = ShelfItem.FromImage(@"d:\SOURCE\img.jpg", false);
        _board.Add([newer]);
        _board.Undo();
        Assert.Equal(newer, Assert.Single(_board.Items));
    }

    [Fact]
    public void BadItemsCannotBecomeActionable()
    {
        Assert.Throws<ArgumentException>(() => ShelfItem.FromText(""));
        Assert.Throws<ArgumentException>(() => ShelfItem.FromPath(@"relative\test.pdf"));
        Assert.Throws<ArgumentException>(() => new ShelfItem(Guid.Empty, ShelfKind.Text, null, "x"));
        Assert.Throws<ArgumentException>(() => new ShelfItem(Guid.NewGuid(), ShelfKind.Text, @"D:\item", "x"));
        Assert.Throws<ArgumentException>(() => new ShelfItem(Guid.NewGuid(), ShelfKind.Folder, @"D:\item", null, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShelfItem(Guid.NewGuid(), (ShelfKind)99, @"D:\item", null));
    }
}
