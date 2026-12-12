using Avalonia;
using Avalonia.Threading;

namespace MioKit.Shelf.Desktop;

// Count full direction changes, not noisy individual mouse move samples.
internal sealed class ShakeDetector
{
    private PixelPoint _start;
    private long _since;
    private int _direction, _extreme, _turns;

    public void Begin(PixelPoint point, long tick)
    {
        _start = point;
        _extreme = point.X;
        _since = tick;
        _direction = _turns = 0;
    }

    public bool Move(PixelPoint point, long tick)
    {
        if (tick - _since > 650 || Math.Abs(point.Y - _start.Y) > 90)
        {
            Begin(point, tick);
            return false;
        }
        var dx = point.X - _extreme;
        if (_direction != 0 && Math.Sign(dx) == _direction)
            _extreme = point.X;
        else if (Math.Abs(dx) >= 42)
        {
            if (_direction != 0) _turns++;
            _direction = Math.Sign(dx);
            _extreme = point.X;
        }
        return _turns >= 3;
    }
}

internal sealed class ShakeInput(Action<PixelPoint> show, Action release) : IMouseInputHandler
{
    private readonly ShakeDetector _motion = new();
    private volatile bool _held, _shown;
    private volatile bool _enabled;

    public string InputHandlerId => ShelfConst.PluginId + ".shake";
    public ushort InputHandlerOrder => 500;
    public bool IsEnableHandler { get => _enabled; set => Enable(value); }
    public bool SupportUp => true;
    public bool SupportDown => true;
    public bool SupportMove => true;
    public bool SupportDoubleClick => false;
    public bool SupportWhere => false;

    public void Enable(bool enabled)
    {
        _enabled = enabled;
        if (!enabled) _held = _shown = false;
    }

    public InputEventHandleResult HandleDown(MouseEventArgs args)
    {
        if (args.CurrentKey == MouseKey.Left && _enabled)
        {
            _held = true;
            _shown = false;
            _motion.Begin(new(args.Position.X, args.Position.Y), Environment.TickCount64);
        }
        return InputEventHandleResult.None;
    }

    public InputEventHandleResult HandleMove(MouseEventArgs args)
    {
        if (_held && !_shown && _enabled)
        {
            var point = new PixelPoint(args.Position.X, args.Position.Y);
            if (_motion.Move(point, Environment.TickCount64))
            {
                _shown = true;
                Dispatcher.UIThread.Post(() => { if (_enabled && _shown) show(point); });
            }
        }
        return InputEventHandleResult.None;
    }

    public InputEventHandleResult HandleUp(MouseEventArgs args)
    {
        if (args.CurrentKey == MouseKey.Left)
        {
            if (_shown) Dispatcher.UIThread.Post(release, DispatcherPriority.Background);
            _shown = _held = false;
        }
        return InputEventHandleResult.None;
    }

    public InputEventHandleResult HandleDoubleClick(MouseEventArgs args) => InputEventHandleResult.None;
    public InputEventHandleResult HandleWheel(MouseEventArgs args) => InputEventHandleResult.None;
}
