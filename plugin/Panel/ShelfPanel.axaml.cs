using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Panel;

public partial class ShelfPanel : UserControl
{
    private ShelfPanelViewModel? Model => DataContext as ShelfPanelViewModel;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _probe;
    private ShelfPanelViewModel? _observed;

    private MenuFlyout? _switcher;
    private MenuFlyout? _menu;

    private void MenuOpened(object? sender, EventArgs args) => _menu = sender as MenuFlyout;

    private void MenuClosed(object? sender, EventArgs args)
    {
        if (ReferenceEquals(sender, _menu)) _menu = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (_lifetime != null && !PreviewPane.IsVisible && !BoardLayer.IsVisible && _menu == null)
                Focus();
        }, DispatcherPriority.Input);
    }

    private void RowMenu(object? sender, ContextRequestedEventArgs args)
    {
        if (sender is not Border card) return;
        var button = card.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Flyout is MenuFlyout);
        if (button?.Flyout is not MenuFlyout menu) return;
        args.Handled = true;
        menu.ShowAt(button);
    }

    private void ChooseBoard(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } vm) return;
        _switcher = new MenuFlyout();
        foreach (var board in vm.Boards)
        {
            var entry = new MenuItem { Header = board.Name, IsEnabled = board != vm.Board };
            entry.Click += (_, _) => vm.SelectedBoard = board;
            _switcher.Items.Add(entry);
        }
        _switcher.Items.Add(new Separator());
        var create = new MenuItem { Header = "新建中转站…" };
        create.Click += NewBoard;
        _switcher.Items.Add(create);
        _switcher.Closed += MenuClosed;
        _switcher.ShowAt(BoardPicker);
    }

    public event Action? DismissRequested;
    public event Action? CopyNextRequested;
    private void CopyNext(object? sender, RoutedEventArgs e) => CopyNextRequested?.Invoke();
    public event Action<ShelfItem>? FloatRequested;
    public bool IsDragging => Model?.Transfer.IsDragging == true;
    public bool IsInteracting => IsDragging || Model?.Busy == true || _switcher?.IsOpen == true ||
                                 _menu?.IsOpen == true || BoardLayer.IsVisible || (PreviewPane.IsVisible && CommitButton.IsVisible) || _gesture != null;

    public ShelfPanel()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnPanelKey, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, ThumbnailPress, RoutingStrategies.Tunnel);
        DragButton.AddHandler(PointerPressedEvent, FooterPress, RoutingStrategies.Tunnel);
        DragDrop.AddDragOverHandler(this, DragOver);
        DragDrop.AddDragLeaveHandler(this, (_, _) => DropLayer.IsVisible = false);
        DragDrop.AddDropHandler(this, AcceptDrop);
        DataContextChanged += (_, _) => ObserveModel();
        AttachedToVisualTree += (_, _) =>
        {
            _lifetime = new();
            ObserveModel();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            Suspend();
            _lifetime?.Cancel();
            _lifetime?.Dispose();
            _lifetime = null;
            ObserveModel();
        };
    }

    private void ObserveModel()
    {
        if (_observed != null) _observed.PropertyChanged -= ModelChanged;
        _observed = _lifetime == null ? null : Model;
        if (_observed != null)
        {
            _observed.PropertyChanged += ModelChanged;
            CheckFiles();
        }
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShelfPanelViewModel.Rows))
        {
            if (_preview != null && !Model!.Rows.Any(r => r.Item.Id == _preview.Item.Id))
                HideOverlay();
            CheckFiles();
        }
        if (e.PropertyName == nameof(ShelfPanelViewModel.CursorIndex) && Model?.HasSelection == true)
            ScrollToCursor();
    }

    public void FocusList()
    {
        Focus();
        CheckFiles();
    }

    public void Suspend()
    {
        _probe?.Cancel();
        EndGesture();
        _menu?.Hide();
        _switcher?.Hide();
        _switcher = null;
        DropLayer.IsVisible = false;
        HideOverlay();
    }

    private void ScrollToCursor()
    {
        if (Model?.CursorIndex is >= 0 and var index)
            Cards.ScrollIntoView(index);
    }

    private void CheckFiles()
    {
        _probe?.Cancel();
        if (Model is not { } vm || _lifetime == null || !vm.Rows.Any(r => !r.IsText)) return;
        _probe = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = CheckFilesAsync(vm, _probe);
    }

    private async Task CheckFilesAsync(ShelfPanelViewModel vm, CancellationTokenSource cts)
    {
        try
        {
            var items = vm.Rows.Select(row => row.Item).ToArray();
            var missing = await vm.Transfer.MissingAsync(items, cts.Token);
            if (!cts.IsCancellationRequested && Model == vm) vm.MarkMissing(missing, reset: true);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!cts.IsCancellationRequested && Model == vm) vm.Notify(error.Message);
        }
        finally
        {
            if (ReferenceEquals(_probe, cts)) _probe = null;
            cts.Dispose();
        }
    }

    private async Task RunAsync(Func<ShelfPanelViewModel, TopLevel, CancellationToken, Task> action)
    {
        if (Model is not { Busy: false } vm || _lifetime == null ||
            TopLevel.GetTopLevel(this) is not { } owner) return;
        var token = _lifetime.Token;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PendingTransfer = finished.Task;
        vm.Busy = true;
        try
        {
            await action(vm, owner, token);
        }
        catch (OperationCanceledException) { }
        catch (MissingItemsException error)
        {
            if (token.IsCancellationRequested) return;
            vm.MarkMissing(error.Missing, reset: false);
            Report(vm, error.Message + (vm.CanExclude ? "可在下方菜单仅选可用项。" : ""));
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested) Report(vm, error.Message);
        }
        finally
        {
            vm.Busy = false;
            finished.TrySetResult();
        }
    }

    private void Report(ShelfPanelViewModel vm, string message)
    {
        vm.Notify(message);
        if (PreviewPane.IsVisible)
        {
            ImageStatus.IsVisible = false;
            PreviewStatus.IsVisible = true;
            PreviewStatus.Text = message;
            ToolTip.SetTip(PreviewStatus, message);
        }
    }

    public Task CollectClipboardAsync() => CollectAsync(null);

    private Task CollectAsync(IDataTransfer? drop) => RunAsync(async (vm, owner, token) =>
    {
        var board = vm.Board;
        // Snapshot the native data object synchronously, before this Drop event returns.
        var items = drop == null
            ? await vm.Transfer.ReadClipboardAsync(owner, token)
            : await vm.Transfer.ReadDropAsync(drop, token);
        token.ThrowIfCancellationRequested();
        if (!vm.Boards.Contains(board)) return;
        var result = board.Add(items, group: items.Count > 1);
        if (vm.Board == board) vm.ShowAdded(result);
        else vm.Notify($"已暂存至「{board.Name}」");
    });

    private Task CopyAsync(IReadOnlyList<ShelfItem> items, TransferMode mode)
    {
        if (items.Count == 0) return Task.CompletedTask;
        return RunAsync(async (vm, owner, token) =>
        {
            await vm.Transfer.CopyAsync(owner, items, mode, token);
            token.ThrowIfCancellationRequested();
            Report(vm, mode switch
            {
                TransferMode.Text => $"已复制 {items.Count} 段文字",
                TransferMode.Image => "已复制图片",
                TransferMode.TextFile => "已复制为 TXT 附件",
                TransferMode.Paths => $"已复制 {items.Count} 个路径",
                _ => $"已复制 {items.Count} 个附件"
            });
        });
    }

    private Task CopySingleAsync(ShelfRow row) =>
        CopyAsync([row.Item], row.IsText ? TransferMode.Text : row.IsImage ? TransferMode.Image : TransferMode.Attachments);

    private Task CopyCurrentAsync(bool fromKeyboard)
    {
        if (Model is not { HasSelection: true } vm) return Task.CompletedTask;
        if (vm.Single != null) return CopySingleAsync(vm.Single);
        var plan = vm.Plan();
        if (fromKeyboard && plan.IsMixed)
        {
            var menu = new MenuFlyout();
            var text = new MenuItem { Header = $"复制 {plan.Texts.Count} 段文字" };
            var files = new MenuItem { Header = $"复制 {plan.Attachments.Count} 个附件" };
            text.Click += async (_, _) => await CopyAsync(plan.Texts, TransferMode.Text);
            files.Click += async (_, _) => await CopyAsync(plan.Attachments, TransferMode.Attachments);
            menu.Items.Add(text);
            menu.Items.Add(files);
            menu.Opened += MenuOpened;
            menu.Closed += MenuClosed;
            menu.ShowAt(PrimaryButton);
            return Task.CompletedTask;
        }
        return plan.Texts.Count > 0 ? CopyAsync(plan.Texts, TransferMode.Text)
            : CopyAsync(plan.Attachments, TransferMode.Attachments);
    }

    private Task CopyDragPayloadAsync()
    {
        if (Model?.Plan() is not { } plan) return Task.CompletedTask;
        return plan.Attachments.Count > 0 ? CopyAsync(plan.Attachments, TransferMode.Attachments)
            : CopyAsync(plan.Texts, TransferMode.Text);
    }

    private async void Paste(object? sender, RoutedEventArgs e) => await CollectClipboardAsync();
    private async void CopyPrimary(object? sender, RoutedEventArgs e) => await CopyCurrentAsync(false);
    private async void CopySecondary(object? sender, RoutedEventArgs e) => await CopyDragPayloadAsync();
    private async void CopyAttachments(object? sender, RoutedEventArgs e) => await CopyDragPayloadAsync();

    private async void CopyPaths(object? sender, RoutedEventArgs e)
    {
        if (Model?.Plan() is not { } plan) return;
        if (plan.Attachments.Any(i => i.IsCached))
        {
            Model.Notify("截图需先另存为文件，或改用复制附件");
            return;
        }
        await CopyAsync(plan.Attachments, TransferMode.Paths);
    }

    private static ShelfRow? RowFrom(object? sender) => (sender as StyledElement)?.DataContext as ShelfRow;

    private async void CopyRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) await CopySingleAsync(row);
        if (_lifetime != null) Focus();
    }

    private async void CopyPath(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) await CopyAsync([row.Item], TransferMode.Paths);
    }

    private async void CopyAsFile(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) await CopyAsync([row.Item], TransferMode.Attachments);
    }

    private async void CopyTextFile(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { IsText: true } row) await CopyAsync([row.Item], TransferMode.TextFile);
    }

    private void ToggleRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) Model?.Select(row, toggle: true);
        Focus();
    }

    private void RemoveRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row && Model is { } vm)
        {
            vm.Select(row);
            vm.Remove();
        }
    }

    private void SelectGroup(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) Model?.SelectGroup(row);
    }

    private void FloatRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) FloatRequested?.Invoke(row.Item);
    }

    private async void RevealRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is not { IsExternal: true } row) return;
        await RunAsync((vm, _, token) => vm.Transfer.LocateAsync(row.Item, token));
    }

    private async void OnPanelKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { } vm || _switcher?.IsOpen == true) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_gesture != null) EndGesture();
            else if (PreviewPane.IsVisible || BoardLayer.IsVisible) CloseOverlay(null, e);
            else if (vm.HasSelection) vm.SelectIds([]);
            else DismissRequested?.Invoke();
            return;
        }
        if (PreviewPane.IsVisible || BoardLayer.IsVisible)
        {
            if (e.Key == Key.Space && PreviewPane.IsVisible && !CommitButton.IsVisible)
            {
                e.Handled = true;
                CloseOverlay(null, e);
            }
            return;
        }
        if (e.Source is TextBox || vm.Busy) return;
        e.Handled = true;
        switch ((e.Key, e.KeyModifiers))
        {
            case (Key.V, KeyModifiers.Control): await CollectClipboardAsync(); break;
            case (Key.C, KeyModifiers.Control): await CopyCurrentAsync(true); break;
            case (Key.Z, KeyModifiers.Control): vm.Undo(); break;
            case (Key.A, KeyModifiers.Control): vm.SelectAll(); break;
            case (Key.Delete, KeyModifiers.None): vm.Remove(); break;
            case (Key.Up or Key.Down, KeyModifiers.None or KeyModifiers.Shift):
                vm.Navigate(e.Key == Key.Down ? 1 : -1, e.KeyModifiers == KeyModifiers.Shift);
                Focus();
                break;
            case (Key.Space, KeyModifiers.None) when e.Source is not Button && vm.Single != null:
                ShowPreview(vm.Single, false);
                break;
            case (Key.F2, KeyModifiers.None) when vm.Single is { IsText: true } row:
                ShowPreview(row, true);
                break;
            default: e.Handled = false; break;
        }
    }
}
