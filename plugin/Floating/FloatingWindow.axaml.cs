using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Xaml.Interactivity;
using MioKit.Sdk.Behaviors;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Transfer;
using Ti.Avalonia.Shadcn.Controls;

namespace MioKit.Shelf.Floating;

public partial class FloatingWindow : ShadWindow
{
    private readonly CancellationTokenSource _lifetime = new();
    private ShelfTransfer _transfer = null!;
    private PointerPressedEventArgs? _press;
    private Point _origin;
    internal FloatingCardModel Model { get; private set; } = null!;

    public FloatingWindow() => InitializeComponent();

    internal void Initialize(FloatingCardModel model, ShelfTransfer transfer, bool preview)
    {
        if (!preview)
            Interaction.GetBehaviors(this).Add(new PluginWindowBehavior { Type = ShelfConst.PluginId });

        _transfer = transfer;
        Model = model;
        DataContext = model;
        if (model.IsImage)
        {
            Width = 480;
            Height = 360;
            Viewport.AddHandler(PointerWheelChangedEvent, ZoomWheel, RoutingStrategies.Tunnel);
            ImageHost.SizeChanged += (_, _) => ScalePhoto();
            Photo.PropertyChanged += PhotoChanged;
            Model.PropertyChanged += ModelChanged;
        }
        Closed += Release;
    }

    private void Release(object? sender, EventArgs e)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        Model.PropertyChanged -= ModelChanged;
        Photo.PropertyChanged -= PhotoChanged;
        Photo.SourcePath = null;
        DataContext = null;
    }

    private void PhotoChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ShelfImage.DimensionsProperty)
            ScalePhoto();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Model.Zoom))
            ScalePhoto();
    }

    private void ScalePhoto()
    {
        if (Photo.PixelWidth <= 0 || Photo.PixelHeight <= 0)
            return;
        var bounds = ImageHost.Bounds;
        // Leave room for layout rounding at fractional desktop scale factors.
        var fit = Math.Min((bounds.Width - 2) / Photo.PixelWidth, (bounds.Height - 2) / Photo.PixelHeight);
        Photo.Width = Math.Max(1, Photo.PixelWidth * fit * Model.Zoom);
        Photo.Height = Math.Max(1, Photo.PixelHeight * fit * Model.Zoom);
    }

    private void ZoomWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0)
            return;
        if (e.Delta.Y > 0)
            Model.ZoomIn();
        else
            Model.ZoomOut();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task<string>> action)
    {
        if (Model.Busy || _lifetime.IsCancellationRequested)
            return;
        var token = _lifetime.Token;
        Model.Busy = true;
        Model.Message = "";
        try
        {
            var result = await action(token);
            if (!token.IsCancellationRequested)
                Model.Message = result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
                Model.Message = ex.Message;
        }
        finally
        {
            Model.Busy = false;
        }
    }

    private Task CopyAsync(IReadOnlyList<ShelfItem> items, TransferMode mode) =>
        RunAsync(async token =>
        {
            await _transfer.CopyAsync(this, items, mode, token);
            return "已复制";
        });

    private async void Copy(object? sender, RoutedEventArgs e) => await CopyAsync(Model.Items, Model.CopyMode);
    private async void CopyPaths(object? sender, RoutedEventArgs e) => await CopyAsync(Model.Items, TransferMode.Paths);

    private async void CopyOne(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ShelfItem item })
            await CopyAsync([item], TransferMode.Attachments);
    }

    private async void Reveal(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ShelfItem item })
            await RunAsync(async token =>
            {
                await _transfer.LocateAsync(item, token);
                return "";
            });
    }

    private async void SaveImage(object? sender, RoutedEventArgs e) =>
        await RunAsync(async token =>
            await _transfer.SaveAsAsync(this, Model.Items, TransferMode.Image, token) ? "已保存" : "");

    private void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control handle || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Model.Busy)
            return;
        _press = e;
        _origin = e.GetPosition(this);
        e.Pointer.Capture(handle);
    }

    private void EndDrag(object? sender, PointerReleasedEventArgs e)
    {
        _press = null;
        if (e.Pointer.Captured == sender)
            e.Pointer.Capture(null);
    }

    private async void MoveDrag(object? sender, PointerEventArgs e)
    {
        if (_press is not { } press || press.Pointer != e.Pointer || e.Pointer.Captured != sender ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var offset = e.GetPosition(this) - _origin;
        if (Math.Abs(offset.X) < 5 && Math.Abs(offset.Y) < 5)
            return;

        _press = null;
        e.Pointer.Capture(null);
        IReadOnlyList<ShelfItem> items = sender is Control { DataContext: ShelfItem item } ? [item] : Model.Items;
        await RunAsync(async token =>
            await _transfer.DragAsync(this, press, items, Model.DragMode, token) == DragDropEffects.None
                ? "未放入目标，内容已保留" : "已拖出，内容仍可取用");
    }
}
