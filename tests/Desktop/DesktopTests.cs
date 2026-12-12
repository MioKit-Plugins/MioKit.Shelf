using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Tests.Desktop;

public sealed class DesktopTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("MioShelf-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly List<string> _messages = [];

    private async Task<ShelfDesktop> Start()
    {
        var desktop = new ShelfDesktop(new ShelfTransfer(_folder), new ShelfStore(_folder),
            true, (message, _) => _messages.Add(message));
        await desktop.StartAsync(Token);
        return desktop;
    }

    [AvaloniaFact]
    public async Task DragIntoHandleSelectCopyNextCloseReopenAndOptInToPersistence()
    {
        var first = await Start();
        try
        {
            var handle = Assert.IsType<EdgeHandle>(first.Handle);
            Assert.False(handle.ShowActivated);
            handle.UpdateLayout();
            using var text = new DataTransfer();
            text.Add(DataTransferItem.CreateText("来自侧边栏"));
            var p = new Point(16, 18);
            foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
                handle.DragDrop(p, step, text, DragDropEffects.Copy, RawInputModifiers.None);
            Assert.Equal("来自侧边栏", Assert.Single(first.Session.Current.Items).Text);
            Assert.Null(first.Main);
            first.Session.Current.Add([ShelfItem.FromText("第二段")]);
            var panel = first.Show(ShelfFilter.All);
            panel.UpdateLayout();
            Assert.Same(panel, first.Show(ShelfFilter.Text));
            await first.ExecuteAsync(ShelfConst.CopyNext, null, Token);
            Assert.Equal("来自侧边栏", await panel.Clipboard!.TryGetTextAsync());
            await first.ExecuteAsync(ShelfConst.CopyNext, null, Token);
            Assert.Equal("第二段", await panel.Clipboard!.TryGetTextAsync());
            panel.Close();
            Assert.Null(first.Main);
            Assert.Equal(2, first.Session.Current.Items.Count);
            first.Configure(first.Settings with { Restore = true, ShowHandle = false });
            Assert.Null(first.Handle);
        }
        finally { await first.StopAsync(); }
        var restored = await Start();
        try
        {
            Assert.True(restored.Model.RestoreOnStartup);
            Assert.Null(restored.Handle);
            Assert.Equal(2, restored.Session.Current.Items.Count);
            restored.Configure(restored.Settings with { Restore = false });
        }
        finally { await restored.StopAsync(); }
        var empty = await Start();
        try { Assert.Empty(empty.Session.Current.Items); }
        finally { await empty.StopAsync(); }
    }

    [AvaloniaFact]
    public async Task OnlyAcceptCopiesAndUnregisterOnStop()
    {
        var desktop = await Start();
        try
        {
            var handle = desktop.Handle!;
            using var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText("不要移走"));
            handle.UpdateLayout();
            foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
                handle.DragDrop(new Point(10, 20), step, data, DragDropEffects.Move, RawInputModifiers.None);
            Assert.Empty(desktop.Session.Current.Items);
            await Assert.ThrowsAsync<InvalidOperationException>(() => desktop.ExecuteAsync(ShelfConst.CaptureFiles, null, Token));
            Assert.NotEmpty(_messages);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => desktop.ExecuteAsync(ShelfConst.Open, null, cancelled.Token));
            Assert.Null(desktop.Main);
        }
        finally { await desktop.StopAsync(); }
        Assert.Null(desktop.Handle);
    }

    [AvaloniaFact]
    public async Task MissingItemDoesNotStallSequentialCopyOrOverwriteClipboard()
    {
        var desktop = await Start();
        try
        {
            var board = desktop.Session.Current;
            var missing = ShelfItem.FromPath(Path.Combine(_folder, "missing.log"));
            board.Add([ShelfItem.FromText("先取"), missing, ShelfItem.FromText("后取")]);
            var clipboard = desktop.Handle!.Clipboard!;
            await desktop.ExecuteAsync(ShelfConst.CopyNext, null, Token);
            Assert.Equal("先取", await clipboard.TryGetTextAsync());
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => desktop.ExecuteAsync(ShelfConst.CopyNext, null, Token));
            Assert.Contains("再次执行", error.Message);
            Assert.Equal("先取", await clipboard.TryGetTextAsync());
            await desktop.ExecuteAsync(ShelfConst.CopyNext, null, Token);
            Assert.Equal("后取", await clipboard.TryGetTextAsync());
            Assert.Equal(3, board.Items.Count);
            Assert.Null(desktop.Main);
        }
        finally { await desktop.StopAsync(); }
    }

    [AvaloniaFact]
    public async Task UnreadableSessionIsNotOverwritten()
    {
        var file = Path.Combine(_folder, "shelf.json");
        await File.WriteAllTextAsync(file, "broken", Token);
        var transfer = new ShelfTransfer(_folder);
        var source = Path.Combine(_folder, "sample.png");
        using (var png = new SkiaSharp.SKBitmap(2, 2))
        using (var output = File.Create(source))
            Assert.True(png.Encode(output, SkiaSharp.SKEncodedImageFormat.Png, 100));
        var old = Assert.Single(await transfer.ReadCapturedAsync(null, source, null, Token));
        var desktop = new ShelfDesktop(transfer, new ShelfStore(_folder), true, (m, _) => _messages.Add(m));
        await desktop.StartAsync(Token);
        ShelfItem current;
        try
        {
            current = Assert.Single(await transfer.ReadCapturedAsync(null, source, null, Token));
            desktop.Session.Current.Add([current]);
            Assert.NotEmpty(_messages);
            desktop.Configure(new(Restore: true));
            Assert.False(desktop.Settings.Restore);
        }
        finally { await desktop.StopAsync(); }
        Assert.Equal("broken", await File.ReadAllTextAsync(file, Token));
        Assert.True(File.Exists(old.Path));
        Assert.False(File.Exists(current.Path));
    }

    [AvaloniaFact]
    public async Task MixedTaskRendersAndLeavesFilesUntouched()
    {
        var desktop = await Start();
        try
        {
            var log = Path.Combine(_folder, "output.log");
            await File.WriteAllTextAsync(log, "demo", Token);
            desktop.Session.Current.Add([ShelfItem.FromPath(log),
                ShelfItem.FromText("打开文件后，标题栏没有更新。"),
                ShelfItem.FromText("切换到另一个窗口后重试。")]);
            var main = desktop.Show(ShelfFilter.All);
            desktop.Model.SelectAll();
            Assert.Equal(2, desktop.Model.Plan().Texts.Count);
            Assert.Single(desktop.Model.Plan().Attachments);
            main.Close();
            main = desktop.Show(ShelfFilter.All);
            Assert.Equal(3, desktop.Model.SelectedCount);
            Assert.Same(main, desktop.Show(ShelfFilter.All));
            Assert.Equal(3, desktop.Model.SelectedCount);
            main.UpdateLayout();
            await Task.Delay(350, Token);
            var output = Environment.GetEnvironmentVariable("SHELF_RENDER_DIR");
            if (output != null)
            {
                Directory.CreateDirectory(output);
                Export(main, "desktop.png");
                Export(desktop.Handle!, "handle.png");
                void Export(Window window, string file)
                {
                    using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1));
                    bitmap.Render(window);
                    bitmap.Save(Path.Combine(output, file), PngBitmapEncoderOptions.Default);
                }
            }
            desktop.Session.Current.Clear();
            Assert.True(desktop.Session.Current.Undo());
            Assert.Equal(3, desktop.Session.Current.Items.Count);
            Assert.Equal("demo", await File.ReadAllTextAsync(log, Token));
        }
        finally { await desktop.StopAsync(); }
    }

    [Fact]
    public void PlacementClampsOnNegativeAndScaledDisplays()
    {
        var screen = new PixelRect(-1920, -200, 1920, 1080);
        var size = PixelSize.FromSize(new Size(440, 570), 1.5);
        Assert.Equal(new PixelPoint(-1920, -200), Placement.Edge(screen, size, true, -1));
        Assert.Equal(new PixelPoint(-660, 25), Placement.Edge(screen, size, false, 2));
        Assert.Equal(new PixelPoint(-686, 25), Placement.Beside(screen, size, new(-5, 840), 21));
        Assert.Equal(new PixelPoint(-1920, -200), Placement.Beside(screen, size, new(-2040, -500), 21));
    }

    [Fact]
    public void ShakeRequiresFastSustainedHorizontalChanges()
    {
        var detector = new ShakeDetector();
        detector.Begin(default, 0);
        Assert.False(detector.Move(new(80, 0), 10));
        Assert.False(detector.Move(new(79, 4), 20));
        Assert.False(detector.Move(new(0, 3), 100));
        Assert.False(detector.Move(new(80, 1), 200));
        Assert.True(detector.Move(new(5, 4), 320));
        detector.Begin(default, 1000);
        for (var i = 1; i < 10; i++)
            Assert.False(detector.Move(new(i % 2 * 100, 12), 1000 + i * 400));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
