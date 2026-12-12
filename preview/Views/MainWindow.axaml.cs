using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;
using Ti.Avalonia.Shadcn.Controls;

namespace Shelf.Preview.Views;

public partial class MainWindow : ShadWindow
{
    private readonly ShelfDesktop _desktop;
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MioKit.Shelf.Preview");
    private bool _stopping;
    private bool _stopped;
    private readonly CancellationTokenSource _lifetime = new();

    public MainWindow()
    {
        InitializeComponent();
        _desktop = new ShelfDesktop(new ShelfTransfer(_root), new ShelfStore(_root), true,
            (message, _) => Status.Text = message);
        DragDrop.AddDragOverHandler(Receiver, (_, e) =>
        {
            e.DragEffects = Accepts(e) ? DragDropEffects.Copy : DragDropEffects.None;
            Receiver.Classes.Set("active", e.DragEffects == DragDropEffects.Copy);
            e.Handled = true;
        });
        DragDrop.AddDragLeaveHandler(Receiver, (_, _) => Receiver.Classes.Remove("active"));
        DragDrop.AddDropHandler(Receiver, (_, e) =>
        {
            Receiver.Classes.Remove("active");
            e.Handled = true;
            var accepted = Accepts(e);
            e.DragEffects = DragDropEffects.None;
            if (!accepted) return;
            try
            {
                var names = e.DataTransfer.TryGetFiles();
                var text = names?.Length > 0 ? string.Join(Environment.NewLine, names.Select(f => f.Name)) :
                    e.DataTransfer.TryGetText();
                if (string.IsNullOrEmpty(text)) return;
                Received.Text = text;
                Hint.IsVisible = false;
                Result.IsVisible = true;
                Result.Offset = default;
                e.DragEffects = DragDropEffects.Copy;
            }
            catch (Exception error) { Status.Text = error.Message; }
        });
        Opened += Initialize;
        Closing += Stop;
    }

    private static bool Accepts(DragEventArgs e) => e.DragEffects.HasFlag(DragDropEffects.Copy) &&
        (e.DataTransfer.Contains(DataFormat.File) || e.DataTransfer.Contains(DataFormat.Text));

    private async void Initialize(object? sender, EventArgs args)
    {
        IsEnabled = false;
        try
        {
            await _desktop.StartAsync(_lifetime.Token);
            if (_stopping) return;
            IsEnabled = true;
            OpenPanel(initial: true);
        }
        catch (OperationCanceledException) when (_stopping) { }
        catch (Exception error) { Status.Text = error.Message; }
    }

    private void Open(object? sender, RoutedEventArgs args) => OpenPanel();

    private void OpenPanel(bool initial = false)
    {
        var existing = _desktop.Main;
        var panel = _desktop.Show(ShelfFilter.All, Position);
        if (existing != null && (panel.Topmost || _desktop.Settings.KeepOpen)) return;
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;

        var area = screen.WorkingArea;
        var gap = (int)Math.Round(16 * screen.Scaling);
        if (existing == null)
            panel.Height = Math.Clamp(area.Height / screen.Scaling, panel.MinHeight, panel.Height);
        var receiver = PixelSize.FromSize(new(Width, Height), screen.Scaling);
        var shelf = PixelSize.FromSize(new(panel.Width, panel.Height), screen.Scaling);
        var spareWidth = area.Width - shelf.Width - gap - receiver.Width;
        var spareHeight = area.Height - shelf.Height - gap - receiver.Height;
        if (spareWidth < 0 && spareHeight >= 0)
        {
            if (initial) Position = new(area.X + Math.Max(0, (area.Width - receiver.Width) / 2),
                area.Bottom - receiver.Height - spareHeight / 2);
            panel.Position = new(area.X + Math.Max(0, (area.Width - shelf.Width) / 2),
                Math.Max(area.Y, Position.Y - gap - shelf.Height));
            return;
        }

        // Only move the receiver on launch. On compact screens leave its right edge reachable.
        if (initial && spareWidth < 0)
        {
            Width = Math.Max(MinWidth, Width + spareWidth / screen.Scaling);
            receiver = PixelSize.FromSize(new(Width, Height), screen.Scaling);
        }
        if (initial) Position = new(Math.Max(area.X, area.Right - receiver.Width - Math.Max(0, spareWidth / 2)),
            area.Y + Math.Max(0, (area.Height - receiver.Height) / 2));
        var x = Position.X - gap - shelf.Width;
        if (x < area.X && Position.X + receiver.Width + gap + shelf.Width <= area.Right)
            x = Position.X + receiver.Width + gap;
        panel.Position = new(Math.Clamp(x, area.X, Math.Max(area.X, area.Right - shelf.Width)),
            Math.Clamp(Position.Y + (receiver.Height - shelf.Height) / 2,
            area.Y, Math.Max(area.Y, area.Bottom - shelf.Height)));
    }

    private async void Add(object? sender, RoutedEventArgs args)
    {
        try
        {
            var files = Path.Combine(_root, "Demo");
            Directory.CreateDirectory(files);
            var log = Path.Combine(files, "界面检查.log");
            if (!File.Exists(log))
            {
                await using var stream = new FileStream(log, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                await stream.WriteAsync("Preview data"u8.ToArray(), _lifetime.Token);
            }
            if (_stopping) return;
            var items = _desktop.Session.Current.Add([
                ShelfItem.FromText("切换项目后，标题栏仍显示上一个项目。"),
                ShelfItem.FromPath(log),
                ShelfItem.FromText("复现步骤\n  1. 打开项目 A\n  2. 切换到项目 B"),
                ShelfItem.FromImage(Path.Combine(AppContext.BaseDirectory, "Assets", "icon.png"), false)
            ]);
            OpenPanel();
            _desktop.Model.ShowAdded(items);
        }
        catch (OperationCanceledException) when (_stopping) { }
        catch (Exception error) { Status.Text = error.Message; }
    }

    private void SwitchTheme(object? sender, RoutedEventArgs args)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = app.ActualThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    private async void Stop(object? sender, WindowClosingEventArgs args)
    {
        if (_stopped) return;
        args.Cancel = true;
        if (_stopping) return;
        _stopping = true;
        _lifetime.Cancel();
        try
        {
            await Task.Yield();
            await _desktop.StopAsync();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); }
        finally
        {
            _lifetime.Dispose();
            _stopped = true;
            Close();
        }
    }
}
