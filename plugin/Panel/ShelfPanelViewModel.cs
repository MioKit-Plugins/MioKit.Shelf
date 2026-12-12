using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Panel;

/// <summary>One projection of the active board. Selection never escapes its filter.</summary>
public sealed partial class ShelfPanelViewModel : ObservableObject, IDisposable
{
    private readonly ShelfSession _session;
    private Guid _boardId;
    private Dictionary<Guid, long> _captureOrder = [];
    private long _nextCapture;
    private readonly Dictionary<Guid, Task> _pendingByBoard = [];
    private readonly HashSet<Guid> _selected = [];
    private Guid? _anchor;
    private Guid? _cursor;
    private bool _disposed;

    internal ShelfTransfer Transfer { get; }
    public Task PendingTransfer { get; internal set; } = Task.CompletedTask;
    public ShelfBoard Board => _session.Current;
    public ShelfCategory[] Categories { get; } =
    [
        new(ShelfFilter.All, "全部"), new(ShelfFilter.Files, "文件"),
        new(ShelfFilter.Text, "文本"), new(ShelfFilter.Images, "图片")
    ];

    public IReadOnlyList<ShelfBoard> Boards => _session.Boards;
    public string BoardName => Board.Name;
    [ObservableProperty] private IReadOnlyList<ShelfRow> _rows = [];
    [ObservableProperty] private bool _restoreOnStartup;
    [ObservableProperty] private string _message = "";
    public ShelfFilter CurrentFilter => Filter;
    private ShelfFilter Filter { get; set; }
    [ObservableProperty] private bool _busy;

    public ShelfPanelViewModel(ShelfSession session, ShelfTransfer transfer)
    {
        _session = session;
        Transfer = transfer;
        _session.Changed += OnChanged;
        Refresh();
    }

    public ShelfBoard? SelectedBoard
    {
        get => Board;
        set
        {
            if (value != null && value.Id != Board.Id)
                _session.Switch(value.Id);
        }
    }

    public bool CanUndo => Board.CanUndo;
    public bool CanClose => Boards.Count > 1;
    public bool IsEmpty => Rows.Count == 0;
    public bool IsFiltered => Filter != ShelfFilter.All;
    public string EmptyTitle => IsFiltered ? "这一类还没有内容" : "拖到这里，稍后取用";
    public string EmptyHint => IsFiltered ? "切换到全部，或继续拖入内容" : "文件、文字和图片都可以放进来";
    public string StorageHint => RestoreOnStartup ? "下次启动恢复" : "退出 MioKit 后清空";
    public int SelectedCount => _selected.Count;
    public bool HasSelection => SelectedCount > 0;
    public bool AllSelected => !IsEmpty && SelectedCount == Rows.Count;
    public string SelectLabel => AllSelected ? "取消全选" : "全选";
    public int CursorIndex => IndexOf(_cursor);
    public string CopyLabel { get; private set; } = "";
    public string DragLabel { get; private set; } = "";
    private string StatusSummary => Message.Length > 0 ? Message : HasSelection
        ? $"已选择 {SelectedCount} 项" : $"{Rows.Count} 项";
    public string Status => IsEmpty && Message.Length == 0 ? StorageHint : $"{StatusSummary}  ·  {StorageHint}";
    public bool HasAttachments { get; private set; }
    public bool CanUngroup { get; private set; }
    public bool CanGroup => SelectedCount > 1;
    public bool HasMissing { get; private set; }
    public bool CanExclude { get; private set; }
    public ShelfRow? Single => SelectedCount == 1 ? Rows.FirstOrDefault(x => x.Selected) : null;
    public ShelfPlan Plan() => Board.Plan(_selected);

    partial void OnRestoreOnStartupChanged(bool value)
    {
        OnPropertyChanged(nameof(StorageHint));
        OnPropertyChanged(nameof(Status));
    }

    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(Status));

    public void Notify(string message) => Message = message;

    private void OnChanged(object? sender, EventArgs args) => Refresh();

    public void Refresh()
    {
        if (_disposed) return;
        if (_boardId != Board.Id)
        {
            _boardId = Board.Id;
            Filter = ShelfFilter.All;
            ClearSelection();
            Message = "";
        }
        OnPropertyChanged(nameof(SelectedBoard));
        OnPropertyChanged(nameof(BoardName));
        OnPropertyChanged(nameof(Board));
        OnPropertyChanged(nameof(CanClose));
        OnPropertyChanged(nameof(CanUndo));
        foreach (var category in Categories)
        {
            category.Active = category.Filter == Filter;
            category.Count = Board.Visible(category.Filter).Count;
        }
        var groups = Board.Items.Where(x => x.GroupId != null)
            .GroupBy(x => x.GroupId!.Value).ToDictionary(g => g.Key, g => g.Count());
        var previous = Rows.ToDictionary(x => x.Item.Id);
        var rows = Board.Visible(Filter).Select(item =>
        {
            var count = item.GroupId is Guid groupId ? groups[groupId] : 0;
            return new ShelfRow(item, count)
            {
                Unavailable = previous.TryGetValue(item.Id, out var old) && old.Unavailable
            };
        }).ToArray();
        // Number same-second screenshots by arrival, retaining that order when the user sorts or filters.
        _captureOrder = Board.Items.Where(i => i.IsCached).ToDictionary(i => i.Id,
            i => _captureOrder.TryGetValue(i.Id, out var sequence) ? sequence : ++_nextCapture);
        ShelfRow.DistinguishSources(rows, _captureOrder);
        Rows = rows;
        _selected.IntersectWith(Rows.Select(row => row.Item.Id));
        OnPropertyChanged(nameof(CurrentFilter));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
        UpdateSelection();
    }

    [RelayCommand]
    public void ShowFilter(ShelfFilter filter)
    {
        ClearSelection();
        Filter = filter;
        Message = "";
        Refresh();
    }

    private void ClearSelection()
    {
        _selected.Clear();
        _anchor = _cursor = null;
    }

    private int IndexOf(Guid? id)
    {
        for (var i = 0; i < Rows.Count; i++)
            if (Rows[i].Item.Id == id) return i;
        return -1;
    }

    public void Select(ShelfRow row, bool toggle = false, bool range = false)
    {
        var index = IndexOf(row.Item.Id);
        if (index < 0) return;
        var anchor = IndexOf(_anchor);
        if (!toggle) _selected.Clear();
        if (range && anchor >= 0)
        {
            for (var i = Math.Min(index, anchor); i <= Math.Max(index, anchor); i++)
                _selected.Add(Rows[i].Item.Id);
        }
        else
        {
            _anchor = row.Item.Id;
            if (!_selected.Add(row.Item.Id)) _selected.Remove(row.Item.Id);
        }
        _cursor = row.Item.Id;
        UpdateSelection();
        OnPropertyChanged(nameof(CursorIndex));
        Message = "";
    }

    public void Navigate(int delta, bool range)
    {
        if (Rows.Count == 0) return;
        var index = CursorIndex;
        index = index < 0 ? (delta < 0 ? Rows.Count - 1 : 0) : Math.Clamp(index + delta, 0, Rows.Count - 1);
        Select(Rows[index], range: range);
    }

    public void SelectIds(IEnumerable<Guid> ids)
    {
        var wanted = ids.ToHashSet();
        ClearSelection();
        foreach (var row in Rows)
        {
            if (!wanted.Contains(row.Item.Id)) continue;
            _selected.Add(row.Item.Id);
            _cursor = row.Item.Id;
            _anchor ??= _cursor;
        }
        Message = "";
        UpdateSelection();
        OnPropertyChanged(nameof(CursorIndex));
    }

    [RelayCommand]
    private void ToggleAll() => SelectIds(AllSelected ? [] : Rows.Select(row => row.Item.Id));

    public void SelectAll() => SelectIds(Rows.Select(row => row.Item.Id));

    public void SelectGroup(ShelfRow row)
    {
        if (row.Item.GroupId is not Guid id) return;
        if (IsFiltered) ShowFilter(ShelfFilter.All);
        SelectIds(Rows.Where(x => x.Item.GroupId == id).Select(x => x.Item.Id));
    }

    private void UpdateSelection()
    {
        var texts = 0;
        var missing = 0;
        Guid? groupId = null;
        var grouped = true;
        foreach (var row in Rows)
        {
            row.Selected = _selected.Contains(row.Item.Id);
            if (!row.Selected) continue;
            if (row.IsText) texts++;
            if (row.Unavailable) missing++;
            groupId ??= row.Item.GroupId;
            grouped &= row.Item.GroupId == groupId && groupId != null;
        }
        HasMissing = missing > 0;
        CanExclude = missing > 0 && missing < SelectedCount;
        CanUngroup = HasSelection && grouped;
        var attachments = SelectedCount - texts;
        HasAttachments = attachments > 0;
        CopyLabel = texts switch
        {
            > 1 => $"合并复制 {texts} 段",
            1 => "复制文字",
            _ when Single?.IsImage == true => "复制图片",
            _ => "复制附件"
        };
        DragLabel = attachments switch
        {
            0 => "拖出文字",
            < 100 => $"拖出 {attachments} 个附件",
            _ => $"拖出附件 {attachments}"
        };
        OnPropertyChanged(nameof(CopyLabel));
        OnPropertyChanged(nameof(DragLabel));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(SelectLabel));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CanGroup));
        OnPropertyChanged(nameof(CanUngroup));
        OnPropertyChanged(nameof(HasAttachments));
        OnPropertyChanged(nameof(HasMissing));
        OnPropertyChanged(nameof(CanExclude));
        OnPropertyChanged(nameof(Single));
    }

    // Start reading the provider immediately. Commit on the UI thread in input order,
    // even when a large screenshot takes longer than the next text capture.
    internal async Task<ShelfAddResult> CollectInOrderAsync(Task<IReadOnlyList<ShelfItem>> reading, CancellationToken token)
    {
        var board = Board;
        var previous = _pendingByBoard.TryGetValue(board.Id, out var pending) ? pending : Task.CompletedTask;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingByBoard[board.Id] = finished.Task;
        try
        {
            await previous;
            var items = await reading;
            token.ThrowIfCancellationRequested();
            if (!Boards.Contains(board))
                throw new InvalidOperationException("原中转站已经关闭，未加入其他站。");
            var result = board.Add(items, group: items.Count > 1);
            if (Board == board) ShowAdded(result);
            else Notify($"已暂存至「{board.Name}」");
            return result;
        }
        finally
        {
            if (_pendingByBoard[board.Id] == finished.Task) _pendingByBoard.Remove(board.Id);
            finished.SetResult();
        }
    }

    public void ShowAdded(ShelfAddResult result)
    {
        var targets = result.Added.Count == 0 ? result.Duplicates : result.Added;
        if (IsFiltered && targets.Select(item => item.Id).Except(Rows.Select(row => row.Item.Id)).Any())
            ShowFilter(ShelfFilter.All);
        SelectIds(targets.Select(item => item.Id));
        var message = result.Added.Count > 0 ? $"已暂存 {result.Added.Count} 项" : "没有新增内容";
        if (result.Duplicates.Count > 0) message += $" · 已有 {result.Duplicates.Count} 项";
        Notify(message);
    }

    public void MarkMissing(IEnumerable<ShelfItem> items, bool reset)
    {
        var ids = items.Select(x => x.Id).ToHashSet();
        foreach (var row in Rows)
            if (reset || ids.Contains(row.Item.Id)) row.Unavailable = ids.Contains(row.Item.Id);
        UpdateSelection();
    }

    [RelayCommand]
    private void ExcludeMissing()
    {
        SelectIds(Rows.Where(x => x.Selected && !x.Unavailable).Select(x => x.Item.Id));
        Notify($"已选择 {SelectedCount} 个可用项");
    }

    [RelayCommand]
    private void Group()
    {
        if (Board.Group(_selected.ToArray())) Notify("已编组，点击组标识选择整组");
    }

    [RelayCommand]
    private void Ungroup()
    {
        if (Plan().Items.FirstOrDefault()?.GroupId is Guid id && Board.Ungroup(id))
            Notify("已拆分整组");
    }

    public bool Move(ShelfRow row, ShelfRow target)
    {
        var index = Board.Items.ToList().FindIndex(x => x.Id == target.Item.Id);
        if (index < 0 || !Board.Move(row.Item.Id, index)) return false;
        Notify("已调整顺序");
        return true;
    }

    [RelayCommand]
    public void Remove()
    {
        var count = SelectedCount;
        if (Board.Remove(_selected.ToArray())) Notify($"已移除 {count} 项，可撤销");
    }

    [RelayCommand]
    private void Clear()
    {
        if (Board.Clear()) Notify("已清空当前站，可撤销");
    }

    [RelayCommand]
    public void Undo()
    {
        if (Board.Undo()) Notify("已撤销");
    }

    public bool Edit(ShelfRow row, string text) => Board.Edit(row.Item.Id, text);

    public bool SetBoardName(string name, bool create)
    {
        if (create)
        {
            _session.Create(name);
            return true;
        }
        return _session.Rename(Board.Id, name);
    }

    public void CloseBoard() => _session.Close(Board.Id);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.Changed -= OnChanged;
    }
}
