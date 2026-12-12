using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using Lucide.Avalonia;
using Interaction = Avalonia.Xaml.Interactivity.Interaction;
using MioKit.Sdk.Behaviors;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Desktop;

// A non-activating drop target with no title chrome. The normal workspace uses ShadWindow.
public partial class EdgeHandle : Window
{
    private PixelPoint? _press;
    private bool _moving, _active;
    private int _count;
    private ShelfSettings _settings = new();
    private ShelfTransfer? _transfer;
    private PixelPoint? _temporary;
    private Screens? _screens;

    internal event Action? OpenRequested;
    internal event Action<ShelfSettings>? Docked;
    internal event Action<IDataTransfer>? Received;

    public EdgeHandle()
    {
        InitializeComponent();
        DragDrop.AddDragOverHandler(this, Over);
        DragDrop.AddDragLeaveHandler(this, (_, _) => Highlight(false));
        DragDrop.AddDropHandler(this, Drop);
        Closed += (_, _) =>
        {
            if (_screens != null) _screens.Changed -= ScreenChanged;
        };
    }

    internal void Setup(ShelfTransfer transfer, bool preview, ShelfSettings settings, int count, PixelPoint? temporary)
    {
        _transfer = transfer;
        _temporary = temporary;
        if (!preview)
            Interaction.GetBehaviors(this).Add(new PluginWindowBehavior { Type = ShelfConst.PluginId });
        if (temporary != null) Width = 108;
        _screens = Screens;
        _screens.Changed += ScreenChanged;
        ToolTip.SetTip(this, "拖入暂存 · 点击展开 · 拖动可贴到任一侧");
        Apply(settings, count);
    }

    private void ScreenChanged(object? sender, EventArgs args) => Place();

    internal void Apply(ShelfSettings settings, int count)
    {
        _settings = settings;
        _count = count;
        Surface.CornerRadius = _temporary != null ? new CornerRadius(12) :
            settings.LeftEdge ? new CornerRadius(0, 12, 12, 0) : new CornerRadius(12, 0, 0, 12);
        UpdateLabel();
        if (!_moving) Place();
    }

    private void UpdateLabel() => Counter.Text = _active ? "松开" :
        _temporary.HasValue ? "拖到这里暂存" : _count > 99 ? "99+" : _count.ToString();

    private void Place(Screen? preferred = null)
    {
        var screen = preferred ?? (_temporary is { } anchor ? Screens.ScreenFromPoint(anchor) :
            Screens.All.Where(x => _settings.Screen != null && x.DisplayName == _settings.Screen)
                .OrderByDescending(x => x.Bounds.X == _settings.ScreenX && x.Bounds.Y == _settings.ScreenY)
                .FirstOrDefault());
        screen ??= Screens.Primary;
        if (screen == null) return;
        var size = PixelSize.FromSize(new(Width, Height), screen.Scaling);
        Position = _temporary is { } point
            ? Placement.Beside(screen.WorkingArea, size, point, (int)(12 * screen.Scaling))
            : Placement.Edge(screen.WorkingArea, size, _settings.LeftEdge, _settings.EdgeRatio);
    }

    private bool Accepts(DragEventArgs e) =>
        e.DragEffects.HasFlag(DragDropEffects.Copy) && _transfer?.CanDrop(e.DataTransfer) == true;

    private void Over(object? sender, DragEventArgs e)
    {
        Highlight(Accepts(e));
        if (!_active && _transfer is { IsDragging: false })
            Counter.Text = e.DragEffects.HasFlag(DragDropEffects.Copy) ? "另存" : "受限";
        e.DragEffects = _active ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Highlight(bool active)
    {
        if (active == _active) { UpdateLabel(); return; }
        _active = active;
        Surface.Classes.Set("active", active);
        Glyph.Kind = active ? LucideIconKind.ArrowDownToLine : LucideIconKind.Inbox;
        UpdateLabel();
    }

    private void Drop(object? sender, DragEventArgs e)
    {
        Highlight(false);
        e.Handled = true;
        e.DragEffects = Accepts(e) ? DragDropEffects.Copy : DragDropEffects.None;
        if (e.DragEffects == DragDropEffects.Copy) Received?.Invoke(e.DataTransfer);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_temporary != null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _press = this.PointToScreen(e.GetPosition(this));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_press is not { } press) return;
        var point = this.PointToScreen(e.GetPosition(this));
        if (!_moving && Math.Abs(press.X - point.X) + Math.Abs(press.Y - point.Y) < 6) return;
        _moving = true;
        if (Screens.ScreenFromPoint(point) is not { } screen) return;
        var area = screen.WorkingArea;
        var height = (int)(Height * screen.Scaling);
        _settings = _settings with {
            Screen = screen.DisplayName, ScreenX = screen.Bounds.X, ScreenY = screen.Bounds.Y,
            LeftEdge = point.X < area.X + area.Width / 2,
            EdgeRatio = Math.Clamp((double)(point.Y - area.Y - height / 2) / Math.Max(1, area.Height - height), 0, 1)
        };
        Place(screen);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_press == null) return;
        var moved = _moving;
        _moving = false;
        _press = null;
        e.Pointer.Capture(null);
        if (moved) Docked?.Invoke(_settings);
        else OpenRequested?.Invoke();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _press = null;
        _moving = false;
        base.OnPointerCaptureLost(e);
    }
}
