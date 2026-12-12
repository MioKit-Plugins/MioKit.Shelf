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
            e.DragEffects &= DragDropEffects.Copy;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(Receiver, (_, e) =>
        {
            e.Handled = true;
            var names = e.DataTransfer.TryGetFiles();
            var text = names?.Length > 0 ? string.Join(Environment.NewLine, names.Select(f => f.Name)) :
                e.DataTransfer.TryGetText();
            e.DragEffects = text == null ? DragDropEffects.None : DragDropEffects.Copy;
            Received.Text = text ?? "未收到文件或文字";
        });
        Opened += Initialize;
        Closing += Stop;
    }

    private async void Initialize(object? sender, EventArgs args)
    {
        IsEnabled = false;
        try
        {
            await _desktop.StartAsync(_lifetime.Token);
            IsEnabled = true;
            Status.Text = "准备就绪。关闭预览窗口将结束试用。";
        }
        catch (OperationCanceledException) when (_stopping) { }
        catch (Exception error) { Status.Text = error.Message; }
    }

    private void Open(object? sender, RoutedEventArgs args) => OpenPanel();

    private void OpenPanel()
    {
        var right = Position.X + (int)Math.Ceiling(Bounds.Width * RenderScaling);
        var bottom = Position.Y + (int)Math.Round(Bounds.Height * RenderScaling / 3);
        var area = Screens.ScreenFromWindow(this)?.WorkingArea;
        var x = area is { } screen && screen.Right - right < Position.X - screen.X ? Position.X : right;
        _desktop.Show(ShelfFilter.All, new Avalonia.PixelPoint(x, bottom));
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
        if (Avalonia.Application.Current is { } app)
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
