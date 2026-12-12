using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Tests.Panel;

public sealed class ShelfWindowFocusTests
{
    private static void Click(Control target)
    {
        var window = TopLevel.GetTopLevel(target)!;
        window.UpdateLayout();
        var p = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
        Assert.True(p.HasValue, $"Missing hit point for {target.Name}");
        window.MouseMove(p.Value);
        window.MouseDown(p.Value, MouseButton.Left);
        window.MouseUp(p.Value, MouseButton.Left);
        window.UpdateLayout();
    }

    private static void KeyStroke(TopLevel window, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        window.KeyPress(key, mods, PhysicalKey.None, null);
        window.KeyRelease(key, mods, PhysicalKey.None, null);
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public async Task TitleMenuUpdatesSettingAndReturnsKeyboardToShelf()
    {
        var session = new ShelfSession();
        session.Current.Add([ShelfItem.FromText("甲"), ShelfItem.FromText("乙")]);
        using var model = new ShelfPanelViewModel(session, new ShelfTransfer(Path.GetTempPath()));
        var window = new ShelfWindow();
        var settings = new ShelfSettings();
        window.Setup(model, settings, preview: true, updated => settings = updated);
        try
        {
            window.Show();
            window.ShelfView.FocusList();
            Click(window.Options);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.True(window.Options.Flyout!.IsOpen);
            Click(window.Keep);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.True(settings.KeepOpen);
            Assert.False(window.Options.Flyout.IsOpen);
            Assert.True(window.ShelfView.IsKeyboardFocusWithin);
            KeyStroke(window, Key.A, RawInputModifiers.Control);
            Assert.Equal(2, model.SelectedCount);
            KeyStroke(window, Key.Escape);
            var label = window.ShelfView.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Text == "甲");
            Click(label);
            KeyStroke(window, Key.Space);
            Assert.True(window.ShelfView.FindControl<Grid>("PreviewPane")!.IsVisible);
        }
        finally { window.Close(); }
    }
}
