using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Xaml.Interactivity;
using MioKit.Sdk.Behaviors;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Storage;
using Ti.Avalonia.Shadcn.Controls;

namespace MioKit.Shelf.Desktop;

public partial class ShelfWindow : ShadWindow
{
    private bool _closed;
    public ShelfWindow() => InitializeComponent();

    internal void Setup(ShelfPanelViewModel model, ShelfSettings settings, bool preview, Action<ShelfSettings> update)
    {
        if (!preview)
            Interaction.GetBehaviors(this).Add(new PluginWindowBehavior { Type = ShelfConst.PluginId });

        ShelfView.DataContext = model;
        ShelfView.DismissRequested += Close;
        Apply(settings);
        if (Options.Flyout != null)
            Options.Flyout.Closed += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (!_closed && IsActive) ShelfView.FocusList();
            }, DispatcherPriority.Input);
        Keep.Click += Changed;
        Restore.Click += Changed;
        Edge.Click += Changed;
        Shake.Click += Changed;
        Closed += (_, _) => { _closed = true; ShelfView.Suspend(); };
        Deactivated += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!_closed && !IsActive && IsVisible && !Keep.IsChecked && !Topmost &&
                Options.Flyout?.IsOpen != true && !ShelfView.IsInteracting)
                Close();
        }, DispatcherPriority.Background);

        void Changed(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
            => update(settings with { KeepOpen = Keep.IsChecked, Restore = Restore.IsChecked,
                                      ShowHandle = Edge.IsChecked, Shake = Shake.IsChecked });
    }

    internal void SetShakeAvailable(bool available) => Shake.IsVisible = available;

    internal void Apply(ShelfSettings settings)
    {
        Keep.IsChecked = settings.KeepOpen;
        Edge.IsChecked = settings.ShowHandle;
        Restore.IsChecked = settings.Restore;
        Shake.IsChecked = settings.Shake;
    }

    internal void MoveBeside(PixelPoint point)
    {
        if ((Screens.ScreenFromPoint(point) ?? Screens.Primary) is not { } screen) return;
        var size = PixelSize.FromSize(new(Width, Height), screen.Scaling);
        Position = Placement.Beside(screen.WorkingArea, size, point, (int)(14 * screen.Scaling));
    }
}
