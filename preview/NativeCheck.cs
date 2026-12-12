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
        var window = new ShelfWindow { Opacity = 0, ShowActivated = false };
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

            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant = variant;
                window.UpdateLayout();
                await Task.Delay(500, token);
                using var frame = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1.5), new Vector(144, 144));
                // Render the window template without the zero opacity used by the native test window.
                frame.Render(window.GetVisualChildren().First());
                frame.Save(Path.Combine(output, variant == ThemeVariant.Dark ? "dark.png" : "light.png"),
                    PngBitmapEncoderOptions.Default);
            }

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
