using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Floating;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Desktop;

/// <summary>UI-thread owner of one enabled plugin session. Preview uses the same windows.</summary>
internal sealed class ShelfDesktop
{
    private readonly ShelfTransfer _transfer;
    private readonly ShelfStore _store;
    private readonly bool _preview;
    private readonly Action<string, Exception?> _feedback;
    private readonly IMouseHook? _mouse;
    private readonly ShakeInput _shake;
    private readonly FloatingCards _cards;
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<Task> _active = [];
    private readonly DispatcherTimer _shakeTimeout = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _saveDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private Task _save = Task.CompletedTask;
    private EdgeHandle? _handle, _popup;
    private bool _ready, _registered, _invalidState, _copying;
    private Guid? _lastAttempt;
    private Guid? _lastBoard;

    internal ShelfSession Session { get; } = new();
    internal ShelfPanelViewModel Model { get; }
    internal ShelfSettings Settings { get; private set; } = new();
    internal ShelfWindow? Main { get; private set; }
    internal EdgeHandle? Handle => _handle;

    public ShelfDesktop(ShelfTransfer transfer, ShelfStore store, bool preview,
        Action<string, Exception?> feedback, IMouseHook? mouse = null)
    {
        _transfer = transfer;
        _store = store;
        _preview = preview;
        _feedback = feedback;
        _mouse = mouse;
        _cards = new FloatingCards(Session, transfer);
        Model = new ShelfPanelViewModel(Session, transfer);
        _shake = new ShakeInput(ShowTemporary, ScheduleDismissal);
        _shakeTimeout.Tick += (_, _) => DismissTemporary();
        _saveDelay.Tick += (_, _) => SaveNow();
    }

    public async Task StartAsync(CancellationToken token)
    {
        Dispatcher.UIThread.VerifyAccess();
        _transfer.BeginSession();
        try
        {
            var saved = await Task.Run(() => _store.LoadAsync(_transfer.OwnsCachedImage, token), token);
            Settings = saved.Settings;
            if (saved.Session != null) Session.Restore(saved.Session);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Do not overwrite an unreadable session or sweep its still-referenced images.
            _invalidState = true;
            _feedback("中转站记录无法读取，本次仅临时使用。原记录已保留。", e);
        }
        if (!_invalidState)
        {
            try { await _transfer.SweepAsync(Session.RetainedItems(), token); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _feedback("旧缓存暂时无法清理。", e);
            }
        }
        token.ThrowIfCancellationRequested();
        Session.Changed += OnChanged;
        _ready = true;
        ApplySettings(Settings);
    }

    public ShelfWindow Show(ShelfFilter filter, PixelPoint? position = null)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!_ready) throw new InvalidOperationException("中转站尚未就绪。");
        if (Model.CurrentFilter != filter) Model.ShowFilter(filter);
        var point = position ?? Placement.Cursor();
        if (Main is not { } window)
        {
            void Setup(ShelfWindow w)
            {
                Main = w;
                w.Setup(Model, Settings, _preview, changed => Configure(Settings with
                {
                    Restore = changed.Restore, Shake = changed.Shake, ShowHandle = changed.ShowHandle,
                    KeepOpen = changed.KeepOpen
                }));
                w.SetShakeAvailable(_mouse != null);
                w.ShelfView.FloatRequested += item => _cards.Show(item, _preview);
                w.ShelfView.CopyNextRequested += () => RunFromWindow(() => CopyNextAsync(_stop.Token));
                w.Closed += (_, _) => { if (Main == w) Main = null; };
                w.MoveBeside(point);
            }
            window = OpenWindow<ShelfWindow>(ShelfConst.Open, Setup);
        }
        else
        {
            if (!Settings.KeepOpen && !window.Topmost) window.MoveBeside(point);
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }
        window.ShelfView.FocusList();
        return window;
    }

    private T OpenWindow<T>(string key, Action<T> initialize) where T : Window, new()
    {
        if (!_preview) return WindowManager.ShowUniqueWindow<T>(key, initialize);
        var window = new T();
        initialize(window);
        window.Show();
        return window;
    }

    private EdgeHandle CreateHandle(PixelPoint? temporary)
    {
        var key = temporary == null ? ShelfConst.ToggleHandle : ShelfConst.PluginId + ".target";
        return OpenWindow<EdgeHandle>(key, handle =>
        {
            handle.Setup(_transfer, _preview, Settings, Session.Current.Items.Count, temporary);
            handle.OpenRequested += () => Show(ShelfFilter.All, new PixelPoint(
                handle.Position.X + (Settings.LeftEdge ? (int)Math.Ceiling(handle.Width * handle.RenderScaling) : 0),
                handle.Position.Y));
            handle.Docked += Configure;
            handle.Received += data => RunFromWindow(() => CollectAsync(_transfer.ReadDropAsync(data, _stop.Token), _stop.Token));
            handle.Closed += (_, _) =>
            {
                if (_handle == handle) _handle = null;
                if (_popup == handle) _popup = null;
            };
        });
    }

    private void ShowTemporary(PixelPoint point)
    {
        if (!_ready || _transfer.IsDragging || !Settings.Shake) return;
        DismissTemporary();
        _popup = CreateHandle(point);
        _shakeTimeout.Interval = TimeSpan.FromSeconds(4);
        _shakeTimeout.Start();
    }

    private void ScheduleDismissal()
    {
        if (_popup == null) return;
        // The global button-up event can precede OLE's synchronous Drop callback.
        _shakeTimeout.Stop();
        _shakeTimeout.Interval = TimeSpan.FromMilliseconds(250);
        _shakeTimeout.Start();
    }

    private void DismissTemporary()
    {
        _shakeTimeout.Stop();
        _popup?.Close();
    }

    internal void Configure(ShelfSettings settings)
    {
        if (!_ready) return;
        if (_invalidState && settings.Restore)
        {
            _feedback("旧记录无法读取。为保护原内容，本次无法启用保存。", null);
            settings = settings with { Restore = false };
        }
        ApplySettings(settings);
        if (!_invalidState) SaveNow();
    }

    private void ApplySettings(ShelfSettings settings)
    {
        Settings = settings;
        Main?.Apply(settings);
        Model.RestoreOnStartup = settings.Restore;
        if (settings.ShowHandle)
        {
            _handle ??= CreateHandle(null);
            _handle.Apply(settings, Session.Current.Items.Count);
        }
        else _handle?.Close();
        if (_mouse != null && _registered != settings.Shake)
        {
            _shake.Enable(settings.Shake);
            if (settings.Shake) _mouse.RegisterHandler(_shake);
            else _mouse.UnregisterHandler(_shake);
            _registered = settings.Shake;
        }
        if (!settings.Shake) DismissTemporary();
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        _handle?.Apply(Settings, Session.Current.Items.Count);
        if (Settings.Restore)
        {
            _saveDelay.Stop();
            _saveDelay.Start();
        }
    }

    private void SaveNow()
    {
        _saveDelay.Stop();
        var settings = Settings;
        var snapshot = settings.Restore ? Session.Capture() : null;
        _save = SaveAfterAsync(_save, settings, snapshot);
    }

    private async Task SaveAfterAsync(Task previous, ShelfSettings settings, ShelfSnapshot? snapshot)
    {
        await previous;
        try { await Task.Run(() => _store.SaveAsync(settings, snapshot, CancellationToken.None)); }
        catch (Exception ex) { _feedback("未能更新中转站本地记录，原保存状态可能仍然有效。", ex); }
    }

    private async void RunFromWindow(Func<Task> action)
    {
        if (!_ready) return;
        try { await Track(action()); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex) { ReportFailure(ex); }
    }

    private async Task Track(Task work)
    {
        _active.Add(work);
        try { await work; }
        finally { _active.Remove(work); }
    }

    internal async Task ExecuteAsync(string id, InvocationSnapshot? snapshot, CancellationToken token)
    {
        if (!_ready) throw new InvalidOperationException("中转站尚未就绪。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _stop.Token);
        linked.Token.ThrowIfCancellationRequested();
        try
        {
            switch (id)
            {
                case ShelfConst.CaptureFiles:
                case ShelfConst.CaptureClipboard:
                    await Track(CollectAsync(_transfer.ReadSnapshotAsync(snapshot, id == ShelfConst.CaptureFiles,
                        linked.Token), linked.Token));
                    break;
                case ShelfConst.CopyNext:
                    await Track(CopyNextAsync(linked.Token));
                    break;
                case ShelfConst.ToggleHandle:
                    Configure(Settings with { ShowHandle = !Settings.ShowHandle });
                    break;
                case ShelfConst.Files: Show(ShelfFilter.Files); break;
                case ShelfConst.Images: Show(ShelfFilter.Images); break;
                case ShelfConst.Text: Show(ShelfFilter.Text); break;
                case ShelfConst.Open: Show(ShelfFilter.All); break;
                default: throw new ArgumentOutOfRangeException(nameof(id));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportFailure(ex);
            throw;
        }
    }

    private void ReportFailure(Exception e)
    {
        var message = e is InvalidOperationException or MissingItemsException
            ? e.Message : "操作未完成，请检查来源和目标后重试。";
        Model.Notify(message);
        _feedback(message, e);
    }

    private async Task CollectAsync(Task<IReadOnlyList<ShelfItem>> read, CancellationToken token)
    {
        var board = Session.Current;
        var items = await read;
        token.ThrowIfCancellationRequested();
        if (!Session.Boards.Contains(board))
            throw new InvalidOperationException("原中转站已经关闭，未加入其他站。");
        var result = board.Add(items, group: items.Count > 1);
        if (Session.Current == board)
            Model.ShowAdded(result);
        _feedback(result.Added.Count > 0 ? $"已暂存 {result.Added.Count} 项" : "这些文件已在中转站", null);
    }

    private async Task CopyNextAsync(CancellationToken token)
    {
        if (_copying) return;
        var board = Session.Current;
        var items = board.Items.ToList();
        if (items.Count == 0) throw new InvalidOperationException("当前中转站为空。");
        var next = _lastBoard == board.Id ? (items.FindIndex(i => i.Id == _lastAttempt) + 1) % items.Count : 0;
        var item = items[next];
        var mode = item.Kind switch
        {
            ShelfKind.Text => TransferMode.Text,
            ShelfKind.Image => TransferMode.Image,
            _ => TransferMode.Attachments
        };
        // Use an existing window's platform clipboard without bringing a panel to the front.
        TopLevel? owner = Main ?? (TopLevel?)_handle;
        owner ??= _preview ? null : TopLevelHelper.GetMainWindowTopLevel();
        if (owner == null) throw new InvalidOperationException("请先打开中转站。");
        _copying = true;
        try
        {
            await _transfer.CopyAsync(owner, [item], mode, token);
            _lastBoard = board.Id;
            _lastAttempt = item.Id;
            var message = $"已复制第 {next + 1}/{items.Count} 项，按 Ctrl+V 粘贴";
            Model.Notify(message);
            _feedback(message, null);
        }
        catch (Exception error) when (error is MissingItemsException or InvalidDataException)
        {
            _lastBoard = board.Id;
            _lastAttempt = item.Id;
            if (error is MissingItemsException && Session.Current == board)
                Model.MarkMissing([item], reset: false);
            var action = items.Count > 1 ? "再次执行可复制下一项。" : "请检查来源。";
            throw new InvalidOperationException($"第 {next + 1} 项无法读取，剪贴板未变。{action}", error);
        }
        finally { _copying = false; }
    }

    public async Task StopAsync()
    {
        var started = _ready;
        _ready = false;
        _shake.Enable(false);
        if (_registered) _mouse?.UnregisterHandler(_shake);
        _registered = false;
        _stop.Cancel();
        _saveDelay.Stop();
        Session.Changed -= OnChanged;
        DismissTemporary();
        _cards.CloseAll();
        Main?.Close();
        _handle?.Close();
        await Model.PendingTransfer;
        Model.Dispose();
        // Window handlers and invoking nodes report their own errors. Drain before cleanup.
        await Task.WhenAll(_active.ToArray()).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing |
            ConfigureAwaitOptions.ContinueOnCapturedContext);
        _stop.Dispose();
        if (!started) return;
        if (_invalidState)
        {
            await _transfer.DiscardSessionImagesAsync();
            return;
        }
        await _save;
        var state = Settings.Restore ? Session.Capture() : null;
        await Task.Run(() => _store.SaveAsync(Settings, state, CancellationToken.None));
        await _transfer.SweepAsync(state?.Boards.SelectMany(b => b.Items) ?? []);
    }
}
