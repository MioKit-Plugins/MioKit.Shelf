using System;
using System.Linq;
using System.Text.Json;
using MioKit.Shelf.Domain;
using Xunit;

namespace MioKit.Shelf.Tests.Domain;

public sealed class ShelfSessionTests
{
    [Fact]
    public void NamedBoards_HaveIndependentContentAndUndoHistory()
    {
        var session = new ShelfSession();
        var first = session.Current;
        first.Add([ShelfItem.FromText("draft")]);
        first.Clear();
        var second = session.Create("  Bug  ");
        Assert.Same(second, session.Current);
        Assert.Equal("Bug", second.Name);
        Assert.False(second.CanUndo);
        Assert.Throws<ArgumentException>(() => session.Create("bug"));
        Assert.Throws<ArgumentException>(() => session.Create("  "));
        Assert.False(session.Rename(first.Id, "BUG "));
        Assert.True(session.Rename(first.Id, " Project "));
        Assert.Equal("Project", first.Name);
        Assert.True(session.Switch(first.Id));
        Assert.True(session.Current.Undo());
        Assert.Empty(second.Items);
        Assert.True(session.Close(first.Id));
        Assert.Same(second, session.Current);
        Assert.False(session.Close(second.Id));
        Assert.False(session.Switch(first.Id));
    }

    [Fact]
    public void Changed_FiresOnceOnCommitAndDetachesClosedBoards()
    {
        var session = new ShelfSession();
        var current = session.Current;
        int changes = 0;
        session.Changed += (sender, _) =>
        {
            Assert.Same(session, sender);
            Assert.Contains(session.Current, session.Boards);
            changes++;
        };

        var items = current.Add([ShelfItem.FromText("a"), ShelfItem.FromText("b")], group: true).Added;
        Assert.Equal(1, changes);
        Assert.False(current.Move(items[0].Id, 0));
        Assert.False(current.Move(items[0].Id, 2));
        Assert.False(current.Group(items.Select(i => i.Id)));
        Assert.False(current.Edit(items[1].Id, "b"));
        Assert.False(current.Remove([]));
        Assert.False(session.Switch(current.Id));
        Assert.Equal(1, changes);

        session.Create("second");
        session.Close(current.Id);
        current.Clear();
        Assert.Equal(3, changes);

        var old = session.Current;
        session.Restore(session.Capture());
        old.Add([ShelfItem.FromText("detached")]);
        Assert.Equal(4, changes);
        session.Current.Add([ShelfItem.FromText("attached")]);
        Assert.Equal(5, changes);
    }

    [Fact]
    public void Snapshots_PreserveIdentityGroupOrderAndTypesButExcludeUndoHistory()
    {
        var session = new ShelfSession();
        session.Current.Add([ShelfItem.FromText("discarded")]);
        session.Current.Clear();
        var first = session.Current;
        var second = session.Create("screenshots");
        second.Add([
            ShelfItem.FromImage(@"D:\cache\shot.png"),
            ShelfItem.FromPath(@"D:\documents", isDirectory: true),
            ShelfItem.FromPath(@"D:\documents\log.txt"),
            ShelfItem.FromText("test\r\n文本")
        ], group: true);

        var snapshot = session.Capture();
        string json = JsonSerializer.Serialize(snapshot);
        Assert.DoesNotContain("discarded", json);
        Assert.DoesNotContain("DisplayName", json);
        second.Clear();
        Assert.Equal(4, snapshot.Boards[1].Items.Count);

        session.Restore(JsonSerializer.Deserialize<ShelfSnapshot>(json)!);
        Assert.Equal(second.Id, session.Current.Id);
        Assert.Equal("screenshots", session.Current.Name);
        Assert.Equal(snapshot.Boards[1].Items, session.Current.Items);
        Assert.Contains(@"D:\cache\shot.png", session.ReferencedCachePaths());
        Assert.True(session.Switch(first.Id));
        Assert.False(session.Current.CanUndo);
    }

    [Fact]
    public void Restore_RejectsMalformedSnapshotsWithoutTouchingLiveSession()
    {
        var session = new ShelfSession();
        var current = session.Current;
        current.Add([ShelfItem.FromText("before")]);
        var original = session.Capture();
        var board = original.Boards[0];
        var duplicatePaths = board with
        {
            Items = [ShelfItem.FromPath(@"D:\item.txt"), ShelfItem.FromPath(@"d:\ITEM.txt")]
        };
        var copy = board with { Id = Guid.NewGuid(), Name = "alternative" };

        Assert.Throws<ArgumentException>(() => session.Restore(original with { Boards = [] }));
        Assert.Throws<ArgumentException>(() => session.Restore(original with { CurrentId = Guid.NewGuid() }));
        Assert.Throws<ArgumentException>(() => session.Restore(original with { Boards = [board, copy with { Id = board.Id }] }));
        Assert.Throws<ArgumentException>(() => session.Restore(original with { Boards = [board, copy with { Name = board.Name }] }));
        Assert.Throws<ArgumentException>(() => session.Restore(original with { Boards = [duplicatePaths] }));
        Assert.Same(current, session.Current);
        Assert.Equal("before", Assert.Single(current.Items).Text);
    }

    [Fact]
    public void CacheRetention_AccountsForInactiveBoardsAndBoundedUndoHistory()
    {
        var session = new ShelfSession();
        var first = session.Current;
        var shot = ShelfItem.FromImage(@"D:\cache\one.png");
        first.Add([shot, ShelfItem.FromImage(@"D:\source\two.jpg", false)]);
        first.Clear();
        var second = session.Create("second");
        var retained = session.RetainedItems();
        Assert.Equal(2, retained.Count);
        Assert.Equal(shot.Path, Assert.Single(session.ReferencedCachePaths()));
        for (int i = 0; i < 20; i++)
        {
            first.Add([ShelfItem.FromText("another")]);
            first.Clear();
        }
        Assert.Empty(session.ReferencedCachePaths());
        Assert.Contains(shot, retained);
        Assert.DoesNotContain(shot, session.RetainedItems());
        second.Add([shot]);
        Assert.Contains(shot.Path!, session.ReferencedCachePaths());
        Assert.True(session.Close(second.Id));
        Assert.Empty(session.ReferencedCachePaths());
    }
}
