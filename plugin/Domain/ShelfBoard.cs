using System;
using System.Collections.Generic;
using System.Linq;

namespace MioKit.Shelf.Domain;

/// <summary>Mutate on the owner thread. Views, plans and snapshots are read-only.</summary>
public sealed class ShelfBoard
{
    private const int UndoLimit = 20;
    private readonly List<ShelfItem> _items;
    private readonly List<Removal> _undo = [];

    // Store only removed entries, so undo cannot discard a later add or text edit.
    private sealed record Removal(
        List<(int Index, ShelfItem Item)> Entries,
        Dictionary<Guid, Guid> DetachedGroups);

    public Guid Id { get; }
    public string Name { get; internal set; }
    public IReadOnlyList<ShelfItem> Items { get; }
    public bool CanUndo => _undo.Count > 0;
    internal event EventHandler? Changed;

    internal ShelfBoard(Guid id, string name, IEnumerable<ShelfItem> items)
    {
        Id = id;
        Name = name;
        _items = items.ToList();
        Items = _items.AsReadOnly();
    }

    public IReadOnlyList<ShelfItem> Visible(ShelfFilter filter) => filter switch
    {
        ShelfFilter.All => Items,
        ShelfFilter.Files => _items.FindAll(i => i.Kind is ShelfKind.File or ShelfKind.Folder),
        ShelfFilter.Images => _items.FindAll(i => i.Kind == ShelfKind.Image),
        ShelfFilter.Text => _items.FindAll(i => i.Kind == ShelfKind.Text),
        _ => throw new ArgumentOutOfRangeException(nameof(filter))
    };

    public ShelfPlan Plan(IEnumerable<Guid> ids)
    {
        var selected = ids.ToHashSet();
        return new ShelfPlan(_items.Where(i => selected.Contains(i.Id)));
    }

    public ShelfAddResult Add(IEnumerable<ShelfItem> items, bool group = false)
    {
        var byPath = _items.Where(i => i.Path is not null)
            .ToDictionary(i => i.Path!, StringComparer.OrdinalIgnoreCase);
        var ids = RetainedItems().Select(i => i.Id).ToHashSet();
        List<ShelfItem> added = [];
        List<ShelfItem> duplicates = [];

        foreach (var incoming in items)
        {
            ArgumentNullException.ThrowIfNull(incoming);
            if (incoming.Path is { } path && byPath.TryGetValue(path, out var existing))
            {
                duplicates.Add(existing);
                continue;
            }

            // Text can be collected twice, even when the caller reuses its snapshot.
            var item = ids.Add(incoming.Id)
                ? incoming.WithGroup(null)
                : new ShelfItem(Guid.NewGuid(), incoming.Kind, incoming.Path, incoming.Text, incoming.IsCached);
            if (item.Path is not null)
                byPath.Add(item.Path, item);
            added.Add(item);
        }

        if (group && added.Count > 1)
        {
            var groupId = Guid.NewGuid();
            for (int i = 0; i < added.Count; i++)
                added[i] = added[i].WithGroup(groupId);
        }
        if (added.Count > 0)
        {
            _items.AddRange(added);
            Notify();
        }
        return new ShelfAddResult(added, duplicates);
    }

    /// <summary>The index is the final position in the full (unfiltered) list.</summary>
    public bool Move(Guid id, int index)
    {
        if (index < 0 || index >= _items.Count)
            return false;
        int source = _items.FindIndex(i => i.Id == id);
        if (source < 0 || source == index)
            return false;
        var item = _items[source];
        _items.RemoveAt(source);
        _items.Insert(index, item);
        Notify();
        return true;
    }

    public bool Group(IEnumerable<Guid> ids)
    {
        var selected = Plan(ids).Items;
        if (selected.Count < 2)
            return false;

        if (selected[0].GroupId is { } existing &&
            selected.All(i => i.GroupId == existing) &&
            _items.Count(i => i.GroupId == existing) == selected.Count)
            return false;

        var members = selected.Select(i => i.Id).ToHashSet();
        var groupId = Guid.NewGuid();
        for (int i = 0; i < _items.Count; i++)
            if (members.Contains(_items[i].Id))
                _items[i] = _items[i].WithGroup(groupId);

        DetachSingletons();
        Notify();
        return true;
    }

    public bool Ungroup(Guid groupId)
    {
        if (!_items.Exists(i => i.GroupId == groupId))
            return false;
        for (int i = 0; i < _items.Count; i++)
            if (_items[i].GroupId == groupId)
                _items[i] = _items[i].WithGroup(null);

        Notify();
        return true;
    }

    public bool Edit(Guid id, string text)
    {
        int index = _items.FindIndex(i => i.Id == id && i.Kind == ShelfKind.Text);
        if (index < 0 || string.IsNullOrEmpty(text) || _items[index].Text == text)
            return false;
        _items[index] = _items[index].WithText(text);
        Notify();
        return true;
    }

    public bool Remove(IEnumerable<Guid> ids)
    {
        var selected = ids.ToHashSet();
        List<(int, ShelfItem)> removed = [];
        for (int i = 0; i < _items.Count; i++)
            if (selected.Contains(_items[i].Id))
                removed.Add((i, _items[i]));

        if (removed.Count == 0)
            return false;
        _items.RemoveAll(item => selected.Contains(item.Id));
        if (_undo.Count == UndoLimit)
            _undo.RemoveAt(0);
        _undo.Add(new Removal(removed, DetachSingletons()));
        Notify();
        return true;
    }

    public bool Clear() => Remove(_items.Select(i => i.Id));

    public bool Undo()
    {
        if (!CanUndo)
            return false;

        var removal = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (item.GroupId is null && removal.DetachedGroups.TryGetValue(item.Id, out var group))
                _items[i] = item.WithGroup(group);
        }

        var ids = _items.Select(i => i.Id).ToHashSet();
        var paths = _items.Select(i => i.Path).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, item) in removal.Entries)
        {
            // A newer reference to the same path takes precedence over an old one.
            if (!ids.Add(item.Id) || (item.Path is not null && !paths.Add(item.Path)))
                continue;
            _items.Insert(Math.Min(index, _items.Count), item);
        }

        DetachSingletons();
        Notify();
        return true;
    }

    internal IEnumerable<ShelfItem> RetainedItems() =>
        _items.Concat(_undo.SelectMany(frame => frame.Entries.Select(entry => entry.Item)));

    private Dictionary<Guid, Guid> DetachSingletons()
    {
        var counts = _items.Where(i => i.GroupId.HasValue).CountBy(i => i.GroupId!.Value).ToDictionary();
        Dictionary<Guid, Guid> detached = [];
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (item.GroupId is not { } group || counts[group] > 1)
                continue;
            detached.Add(item.Id, group);
            _items[i] = item.WithGroup(null);
        }
        return detached;
    }

    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);
}
