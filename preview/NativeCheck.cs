using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Floating;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;
using SkiaSharp;

namespace Shelf.Preview;

/// <summary>Windows smoke test with isolated files. No global input or clipboard writes.</summary>
internal static class NativeCheck
{
    public static async Task RunAsync(IClassicDesktopStyleApplicationLifetime desktop, string output)
    {
        var root = Directory.CreateTempSubdirectory("Shelf-");
        Directory.CreateDirectory(output);
        var status = Path.Combine(output, "check.txt");
        var code = 1;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await CheckAsync(root.FullName, output, timeout.Token);
            File.WriteAllText(status, "PASS: Windows native shelf, OLE text / HDROP / image, 3-directory transfer, two snapshots, mixed report and restart.");
            code = 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(status, e.ToString());
        }
        finally
        {
            root.Delete(true);
            desktop.Shutdown(code);
        }
    }

    private static async Task CheckAsync(string root, string output, CancellationToken token)
    {
        var transfer = new ShelfTransfer(root);
        var store = new ShelfStore(root);
        var session = new ShelfSession();
        using var model = new ShelfPanelViewModel(session, transfer);
        var window = Hidden<ShelfWindow>();
        window.Setup(model, new(KeepOpen: true), true, _ => { });
        window.Show();
        try
        {
            await NativeOleCheck.RunAsync(window, root, token);
            var files = new List<string>();
            foreach (var folder in new[] { "下载", "桌面", "项目" })
            {
                var directory = Directory.CreateDirectory(Path.Combine(root, "演示资料", folder));
                var path = Path.Combine(directory.FullName, folder == "项目" ? "运行日志.log" : "操作记录.txt");
                await File.WriteAllTextAsync(path, folder, token);
                session.Current.Add(await transfer.ReadPathsAsync([path], token));
                files.Add(path);
            }

            async Task<string[]> Attachments(IReadOnlyList<ShelfItem> items)
            {
                using var payload = await transfer.PrepareAsync(window.StorageProvider, items, TransferMode.Attachments, token);
                return ((IDataTransfer)payload).TryGetFiles()!.Select(i => i.TryGetLocalPath()!).ToArray();
            }

            var batch = await Attachments(session.Current.Items);
            Require(files.SequenceEqual(batch), "Duplicate file name lost its directory");
            static object Fixture(string path) => new
            {
                name = Path.GetFileName(path), bytes = Convert.ToBase64String(File.ReadAllBytes(path))
            };
            var namesakes = batch.Take(2).Select(Fixture).ToArray();
            Require((await Attachments(session.Current.Items.Take(2).ToArray())).Length == 2, "Subset failed");
            File.Delete(files[1]);
            var missing = await transfer.MissingAsync(session.Current.Items, token);
            Require(missing.Count == 1 && missing[0].Path == files[1], "Missing item was not identified");
            Require(session.Current.Remove(missing.Select(x => x.Id)) && session.Current.Undo(), "Undo failed");

            session.Create("反馈材料");
            var source = Path.Combine(root, "capture.png");
            WriteChart(source, second: false);
            var picture1 = (await transfer.ReadCapturedAsync(null, source, null, token)).Single();
            WriteChart(source, second: true);
            var picture2 = (await transfer.ReadCapturedAsync(null, source, null, token)).Single();
            var unrelated = await transfer.ReadCapturedAsync(null, null, "剪贴板已被其他内容替换", token);
            Require(unrelated.Single().Kind == ShelfKind.Text, "Subsequent clipboard operation failed");
            File.Delete(source);
            Require(picture1.Path != picture2.Path && File.Exists(picture1.Path) && File.Exists(picture2.Path),
                "Clipboard pictures depended on a temporary source");

            var board = session.Current;
            var a = ShelfItem.FromText("切换项目后，标题栏仍显示上一个项目");
            var b = ShelfItem.FromText("复现步骤\n  1. 打开项目 A\n  2. 切换到项目 B");
            board.Add([b, a, ShelfItem.FromPath(files[2]), picture1, picture2]);
            board.Move(board.Items[1].Id, 0);
            model.SelectAll();
            var plan = model.Plan();
            Require(plan.Texts.Count == 2 && plan.Attachments.Count == 3, "Mixed selection size");
            using var text = await transfer.PrepareAsync(window.StorageProvider, plan.Texts, TransferMode.Text, token);
            Require(((IDataTransfer)text).TryGetText() == a.Text + Environment.NewLine + b.Text, "Text order");
            var paths = await Attachments(plan.Attachments);
            Require(paths.Length == 3 && paths[0] == files[2] && paths[1] != picture1.Path &&
                paths[2] != picture2.Path && paths.All(File.Exists), "Attachment integrity");
            using var image = await transfer.PrepareAsync(window.StorageProvider, [picture1], TransferMode.Image, token);
            Require(((IDataTransfer)image).TryGetBitmap()?.PixelSize == new PixelSize(680, 420), "First picture dimensions");
            using (var first = SKBitmap.Decode(paths[1]))
            using (var second = SKBitmap.Decode(paths[2]))
                Require(first is { Width: 680, Height: 420 } && second is { Width: 560, Height: 400 } &&
                    first.GetPixel(0, 0) != second.GetPixel(0, 0), "Two distinct PNGs");
            Require(board.Items.Count == 5, "Output consumed the batch");
            // Carry only this test's synthetic content into a second process, never machine paths.
            var fixture = new
            {
                namesakes, text = ((IDataTransfer)text).TryGetText(),
                attachments = paths.Select(Fixture).ToArray()
            };
            await File.WriteAllTextAsync(Path.Combine(output, "browser-fixture.json"),
                System.Text.Json.JsonSerializer.Serialize(fixture), token);

            await RenderPairAsync(window, output, "", token);
            await RenderExamplesAsync(root, output, transfer, token);

            var ids = board.Items.Select(i => i.Id).ToArray();
            board.Clear();
            Require(board.Items.Count == 0 && board.Undo() && ids.SequenceEqual(board.Items.Select(i => i.Id)),
                "Reset and undo must preserve the original order");
            await store.SaveAsync(new(Restore: true), session.Capture(), token);
            var loaded = await store.LoadAsync(transfer.OwnsCachedImage, token);
            session.Restore(loaded.Session!);
            Require(session.Current.Items.Count == 5 && session.Boards.Count == 2, "Reload");
            await transfer.SweepAsync([], token);
            Require(paths.All(File.Exists) && !File.Exists(picture1.Path), "Delayed handoff or cache ownership");
            Require(await File.ReadAllTextAsync(files[2], token) == "项目", "Original changed");
        }
        finally { window.Close(); }
    }

    private static T Hidden<T>() where T : Window, new() => new()
    {
        Opacity = 0, ShowActivated = false, ShowInTaskbar = false, Topmost = false,
        WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-30000, -30000)
    };

    private static async Task RenderPairAsync(Window window, string output, string prefix, CancellationToken token)
    {
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            Application.Current!.RequestedThemeVariant = theme;
            window.UpdateLayout();
            await Task.Delay(250, token);
            // Decode is asynchronous. Never publish an apparently empty thumbnail while waiting for I/O.
            while (true)
            {
                token.ThrowIfCancellationRequested();
                window.UpdateLayout();
                var images = window.GetVisualDescendants().OfType<ShelfImage>()
                    .Where(i => i.IsEffectivelyVisible && i.SourcePath != null).ToArray();
                Require(!images.Any(i => i.Failed), "Preview fixture image did not decode");
                if (images.All(i => i.Source != null)) break;
                await Task.Delay(16, token);
            }

            var name = prefix + (theme == ThemeVariant.Dark ? "dark.png" : "light.png");
            using var frame = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1.5), new Vector(144, 144));
            // Render the template without the zero opacity used by the offscreen host.
            frame.Render(window.GetVisualChildren().First());
            frame.Save(Path.Combine(output, name), PngBitmapEncoderOptions.Default);
        }
    }

    private static async Task RenderExamplesAsync(string root, string output, ShelfTransfer transfer, CancellationToken token)
    {
        // Separate fixtures keep the transfer, browser and restart checks independent of visual examples.
        var session = new ShelfSession();
        using var model = new ShelfPanelViewModel(session, transfer);
        var window = Hidden<ShelfWindow>();
        window.Setup(model, new(KeepOpen: true), true, _ => { });
        window.Show();
        try
        {
            await RenderPairAsync(window, output, "empty-", token);
            var board = session.Create("六月运营月报");
            var folder = Directory.CreateDirectory(Path.Combine(root, "运营资料", "月报")).FullName;
            var images = Directory.CreateDirectory(Path.Combine(folder, "配图素材"));
            var chart = Path.Combine(folder, "每周访问趋势.png");
            var csv = Path.Combine(folder, "渠道明细.csv");
            WriteVisitsChart(chart);
            await File.WriteAllTextAsync(csv, "来源,访问量\n搜索,3892\n推荐,1537\n直接,971", token);
            var image = ShelfItem.FromImage(chart, isCached: false);
            var text = ShelfItem.FromText("周五前确认渠道数据\n\n  1. 核对搜索和推荐流量\n  2. 补上活动期间的访问趋势");
            board.Add([text, image, ShelfItem.FromPath(csv), ShelfItem.FromPath(images.FullName, isDirectory: true),
                ShelfItem.FromText("本月共收到 128 份读者反馈。")]);
            await RenderPairAsync(window, output, "unselected-", token);
            model.Select(model.Rows.Single(row => row.Item == image));
            Require(model.Single?.Item == image, "Single image not selected");
            await RenderPairAsync(window, output, "single-", token);

            foreach (var item in new[] { image, text })
            {
                var card = Hidden<FloatingWindow>();
                card.Initialize(new FloatingCardModel(board, item), transfer, preview: true);
                card.Show();
                try
                {
                    await RenderPairAsync(card, output, item.Kind == ShelfKind.Image ? "floating-image-" : "floating-text-", token);
                }
                finally { card.Close(); }
            }

            window.Width = window.MinWidth;
            var narrow = session.Create("六月运营月报与读者满意度调查明细（第三轮复核）");
            var responses = Directory.CreateDirectory(Path.Combine(folder, "问卷导出"));
            var items = new List<ShelfItem>();
            for (int i = 1; i <= 128; i++)
            {
                var path = Path.Combine(responses.FullName, $"六月读者满意度调查第 {i:D3} 份完整答卷.csv");
                await File.WriteAllTextAsync(path, $"编号,评分\n{i},{3 + i % 3}", token);
                items.Add(ShelfItem.FromPath(path));
                items.Add(ShelfItem.FromText($"读者 {i:D3} 的反馈已整理，等待运营同事复核。"));
            }
            narrow.Add(items);
            model.SelectAll();
            Require(model.Plan() is { Attachments.Count: 128, Texts.Count: 128 }, "Narrow selection size");
            window.UpdateLayout();
            window.ShelfView.FindControl<ItemsControl>("Cards")?.ScrollIntoView(0);
            await RenderPairAsync(window, output, "narrow-", token);
            Require(Math.Abs(window.Bounds.Width - window.MinWidth) < 1, "Minimum width not applied");
        }
        finally { window.Close(); }
    }

    // A legible example for the image card. Weekly counts match the channel totals in 渠道明细.csv.
    private static void WriteVisitsChart(string path)
    {
        using var bitmap = new SKBitmap(680, 420);
        using var canvas = new SKCanvas(bitmap);
        using var ink = new SKPaint { IsAntialias = true };
        using var typeface = SKTypeface.FromFamilyName("Microsoft YaHei UI");
        using var title = new SKFont(typeface, 30);
        using var label = new SKFont(typeface, 21);
        var navy = new SKColor(24, 50, 74);
        var teal = new SKColor(13, 131, 128);
        var muted = new SKColor(78, 102, 124);
        canvas.Clear(new SKColor(240, 247, 249));
        ink.Color = navy;
        canvas.DrawText("每周访问量", 44, 61, SKTextAlign.Left, title, ink);
        ink.Color = muted;
        canvas.DrawText("6 月合计   6,400 次", 636, 59, SKTextAlign.Right, label, ink);
        ink.Color = new SKColor(201, 219, 229);
        for (int y = 110; y <= 350; y += 60) canvas.DrawLine(44, y, 636, y, ink);
        int[] counts = [1112, 1464, 1752, 2072];
        for (var i = 0; i < counts.Length; i++)
        {
            var x = 118 + i * 148;
            var top = 350 - counts[i] / 10f;
            ink.Color = i == counts.Length - 1 ? teal : new SKColor(100, 169, 211);
            canvas.DrawRoundRect(new SKRect(x - 40, top, x + 40, 350), 8, 8, ink);
            ink.Color = navy;
            canvas.DrawText($"{counts[i]}", x, top - 13, SKTextAlign.Center, label, ink);
            ink.Color = muted;
            canvas.DrawText($"第 {i + 1} 周", x, 388, SKTextAlign.Center, label, ink);
        }
        using var output = File.Create(path);
        Require(bitmap.Encode(output, SKEncodedImageFormat.Png, 100), "Monthly report chart encoding");
    }

    // Reuse the same incoming path for two visibly different captures, as clipboard providers often do.
    private static void WriteChart(string path, bool second)
    {
        using var bitmap = new SKBitmap(second ? 560 : 680, second ? 400 : 420);
        using var surface = new SKCanvas(bitmap);
        using var ink = new SKPaint { IsAntialias = true };
        surface.Clear(second ? new SKColor(20, 41, 62) : new SKColor(236, 242, 254));
        ink.Color = second ? new SKColor(46, 67, 88) : SKColors.White;
        surface.DrawRoundRect(new SKRect(24, 24, bitmap.Width - 24, bitmap.Height - 24), 18, 18, ink);
        ink.Color = second ? new SKColor(145, 228, 195) : new SKColor(58, 109, 222);
        surface.DrawRoundRect(new SKRect(52, 60, 232, 81), 10, 10, ink);
        int[] values = second ? [40, 78, 88, 162, 90, 188, 134, 228] : [220, 105, 144, 88, 180, 102, 76, 54];
        float unit = (bitmap.Width - 98f) / values.Length;
        for (var i = 0; i < values.Length; ++i)
        {
            var x = 52 + unit * i;
            var baseline = bitmap.Height - 56;
            surface.DrawRoundRect(new SKRect(x, baseline - values[i], x + unit * .7f, baseline), 7, 7, ink);
        }
        using var output = File.Create(path);
        Require(bitmap.Encode(output, SKEncodedImageFormat.Png, 100), "Capture fixture encoding");
    }

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
}
