using System;
using System.Collections.Generic;
using System.Linq;

namespace MioKit.Shelf.Domain;

public sealed record ShelfSnapshot(Guid CurrentId, IReadOnlyList<ShelfBoardSnapshot> Boards);

public sealed record ShelfBoardSnapshot(Guid Id, string Name, IReadOnlyList<ShelfItem> Items);

/// <summary>One session per plugin scope. Mutations and notifications are synchronous.</summary>
public sealed class ShelfSession
{
    private readonly List<ShelfBoard> _boards = [];

    public IReadOnlyList<ShelfBoard> Boards { get; }
    public ShelfBoard Current { get; private set; }
    public event EventHandler? Changed;

    public ShelfSession()
    {
        Boards = _boards.AsReadOnly();
        Current = new ShelfBoard(Guid.NewGuid(), "中转站", []);
        Attach(Current);
    }

    public ShelfBoard Create(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_boards.Exists(b => SameName(b.Name, name.Trim())))
            throw new ArgumentException("已有同名中转站。", nameof(name));
        var board = new ShelfBoard(Guid.NewGuid(), name.Trim(), []);
        Attach(board);
        Current = board;
        Notify();
        return board;
    }

    public bool Switch(Guid boardId)
    {
        var board = _boards.Find(b => b.Id == boardId);
        if (board is null || board == Current)
            return false;
        Current = board;
        Notify();
        return true;
    }

    public bool Close(Guid boardId)
    {
        int index = _boards.FindIndex(b => b.Id == boardId);
        if (_boards.Count == 1 || index < 0)
            return false;
        _boards[index].Changed -= BoardChanged;
        _boards.RemoveAt(index);
        if (Current.Id == boardId)
            Current = _boards[Math.Min(index, _boards.Count - 1)];
        Notify();
        return true;
    }

    public bool Rename(Guid boardId, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        var board = _boards.Find(b => b.Id == boardId);
        var trimmed = name.Trim();
        if (board is null || board.Name == trimmed || _boards.Exists(b => b != board && SameName(b.Name, trimmed)))
            return false;
        board.Name = trimmed;
        Notify();
        return true;
    }

    /// <summary>Undo history is session-local and intentionally excluded from persistence.</summary>
    public ShelfSnapshot Capture() => new(Current.Id, _boards
        .Select(b => new ShelfBoardSnapshot(b.Id, b.Name, b.Items.ToArray()))
        .ToArray());

    /// <summary>Validates the complete replacement before detaching a live board.</summary>
    public void Restore(ShelfSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Boards is not { Count: > 0 })
            throw new ArgumentException("没有可恢复的中转站。", nameof(snapshot));

        HashSet<Guid> ids = [];
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        List<ShelfBoard> replacement = [];
        foreach (var board in snapshot.Boards)
        {
            if (board is null || board.Id == Guid.Empty || !ids.Add(board.Id) ||
                string.IsNullOrWhiteSpace(board.Name) || !names.Add(board.Name.Trim()) || board.Items is null)
                throw new ArgumentException("中转站的标识、名称或内容无效。", nameof(snapshot));

            HashSet<Guid> itemIds = [];
            HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
            foreach (var item in board.Items)
            {
                if (item is null || !itemIds.Add(item.Id) || (item.Path is not null && !paths.Add(item.Path)))
                    throw new ArgumentException("中转站含无效或重复条目。", nameof(snapshot));
            }
            replacement.Add(new ShelfBoard(board.Id, board.Name.Trim(), board.Items));
        }
        var current = replacement.Find(b => b.Id == snapshot.CurrentId)
            ?? throw new ArgumentException("记录中的当前中转站不存在。", nameof(snapshot));

        foreach (var board in _boards)
            board.Changed -= BoardChanged;
        _boards.Clear();
        foreach (var board in replacement)
            Attach(board);
        Current = current;
        Notify();
    }

    /// <summary>Capture retained entries on the owner thread before background cleanup.</summary>
    public IReadOnlyList<ShelfItem> RetainedItems() => _boards.SelectMany(b => b.RetainedItems()).ToArray();

    /// <summary>Live references, including entries that undo can still restore.
    /// The cache owner must independently verify ownership before deleting any file.</summary>
    public IReadOnlySet<string> ReferencedCachePaths() => _boards
        .SelectMany(b => b.RetainedItems())
        .Where(i => i.IsCached)
        .Select(i => i.Path!)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool SameName(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private void Attach(ShelfBoard board)
    {
        board.Changed += BoardChanged;
        _boards.Add(board);
    }

    private void BoardChanged(object? sender, EventArgs e) => Notify();
    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);
}
