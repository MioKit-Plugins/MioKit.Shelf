using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using MioKit.Sdk;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Transfer;
using SkiaSharp;

namespace MioKit.Shelf.Tests.Transfer;

public sealed class ShelfTransferTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("MioKit-ShelfTests-");
    private readonly ShelfTransfer _transfer;
    private string FilePath(string name) => Path.Combine(_root.FullName, name);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ShelfTransferTests() => _transfer = new ShelfTransfer(_root.FullName);

    public void Dispose() => _root.Delete(recursive: true);

    private string CreatePng(string name = "摄影 #.PNG")
    {
        var path = FilePath(name);
        using var bitmap = new SKBitmap(7, 5);
        bitmap.Erase(SKColors.Transparent);
        bitmap.SetPixel(6, 1, SKColors.SteelBlue);
        using var file = File.Create(path);
        Assert.True(bitmap.Encode(file, SKEncodedImageFormat.Png, 100));
        return path;
    }

    private static void CheckPng(string path)
    {
        using var bitmap = SKBitmap.Decode(path);
        Assert.Equal(7, bitmap.Width);
        Assert.Equal(5, bitmap.Height);
        Assert.Equal(SKColors.SteelBlue, bitmap.GetPixel(6, 1));
        Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
    }

    [Fact]
    public async Task Snapshot_UsesOnlyActiveExplorer()
    {
        var a = CreatePng();
        var b = FilePath("Directory.jpg");
        Directory.CreateDirectory(b);
        var context = new ExplorerContext
        {
            ActiveIndex = 1,
            ExplorerWindowSource =
            [
                new ExplorerWindowInfo { SelectedPaths = [FilePath("missing")] },
                new ExplorerWindowInfo { SelectedPaths = [a, b] }
            ]
        };

        var items = await _transfer.ReadExplorerAsync(context, Token);
        Assert.Equal(ShelfKind.Image, items[0].Kind);
        Assert.Equal(a, items[0].Path);
        Assert.False(items[0].IsCached);
        Assert.Equal(ShelfKind.Folder, items[1].Kind);
        Assert.Equal("clipboard", (await _transfer.ReadCapturedAsync(null, null, "clipboard", Token)).Single().Text);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Snapshot_InvalidOrEmptyExplorerDoesNotFallBackToClipboard(int activeIndex)
    {
        var context = new ExplorerContext { ActiveIndex = activeIndex, ExplorerWindowSource = [new ExplorerWindowInfo()] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => _transfer.ReadExplorerAsync(context, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _transfer.ReadSnapshotAsync(null, true, Token));
    }

    [Fact]
    public async Task Snapshot_StableFileFormatTakesPriorityOverTextAndBitmap()
    {
        var original = CreatePng();
        var item = Assert.Single(await _transfer.ReadCapturedAsync([original], FilePath("not-read"), "wrong", Token));
        Assert.Equal(original, item.Path);
        Assert.False(item.IsCached);
        await _transfer.SweepAsync([], Token);
        CheckPng(original);
    }

    [Fact]
    public async Task TemporaryClipboardPaths_AreDetachedBeforeNextCopy()
    {
        Directory.CreateDirectory(FilePath("ClipboardTmp"));
        var scratch = CreatePng(Path.Combine("ClipboardTmp", "temp.png"));
        var original = CreatePng();
        var fileOnly = Assert.Single(await _transfer.ReadPathsAsync([scratch], Token));
        var matchingPaths = Assert.Single(await _transfer.ReadCapturedAsync([original], original, null, Token));
        File.Delete(scratch);
        File.Delete(original);
        var bitmap = Assert.Single(await _transfer.ReadCapturedAsync([scratch], matchingPaths.Path, null, Token));
        foreach (var item in new[] { fileOnly, matchingPaths, bitmap })
        {
            Assert.True(item.IsCached);
            CheckPng(item.Path!);
        }
    }

    [Fact]
    public async Task Snapshot_CopiesFullImageImmediatelyAndSweepsOnlyUnretainedCaches()
    {
        var source = CreatePng();
        var first = Assert.Single(await _transfer.ReadCapturedAsync(null, source, "wrong", Token));
        var second = Assert.Single(await _transfer.ReadCapturedAsync(null, source, "wrong", Token));
        File.Delete(source);
        Assert.NotEqual(first.Path, second.Path);
        Assert.True(first.IsCached);
        Assert.True(_transfer.OwnsCachedImage(first.Path!));
        CheckPng(first.Path!);
        var foreign = CreatePng(Path.Combine("ShelfCache", "personal.png"));
        var spoof = FilePath(Path.GetFileName(first.Path!));
        File.Copy(first.Path!, spoof);
        Assert.False(_transfer.OwnsCachedImage(spoof));
        Assert.False(_transfer.OwnsCachedImage(foreign));
        await _transfer.SweepAsync([first], Token);
        Assert.True(File.Exists(first.Path));
        Assert.False(File.Exists(second.Path));
        await _transfer.SweepAsync([], Token);
        Assert.False(File.Exists(first.Path));
        CheckPng(spoof);
        CheckPng(foreign);
    }

    [Fact]
    public async Task PhysicalFiles_ValidateBeforeSendingAndDoNotChangeOriginals()
    {
        var photo = CreatePng();
        var good = FilePath("working.txt");
        File.WriteAllText(good, "keep");
        var items = await _transfer.ReadPathsAsync([good, photo], Token);
        File.Delete(photo);
        var missing = await _transfer.MissingAsync([..items, ShelfItem.FromText(photo)], Token);
        Assert.Equal(items[1], Assert.Single(missing));
        var error = await Assert.ThrowsAsync<MissingItemsException>(
            () => _transfer.PrepareAsync(null!, items, TransferMode.Attachments, Token));
        Assert.Equal(items[1], Assert.Single(error.Missing));
        Assert.Equal("keep", File.ReadAllText(good));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _transfer.ReadPathsAsync(["relative.txt"], Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _transfer.ReadPathsAsync([Path.Combine(Path.GetTempPath(), "7zO1234", "temp.pdf")], Token));
    }

    [Fact]
    public async Task TextThatLooksLikeAPathOrURLRemainsTextAndIsJoinedInBoardOrder()
    {
        var path = CreatePng();
        using var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText(path));
        Assert.True(_transfer.CanDrop(transfer));
        var a = Assert.Single(await _transfer.ReadDropAsync(transfer, Token));
        var b = ShelfItem.FromText("https://example.com/");
        var c = ShelfItem.FromText("\t  two\n\n lines ");
        Assert.Equal(ShelfKind.Text, a.Kind);
        using var data = await _transfer.PrepareAsync(null!, [a, b, c], TransferMode.Text, Token);
        var expected = string.Join(Environment.NewLine, path, b.Text, c.Text);
        Assert.Equal(expected, ((IDataTransfer)data).TryGetText());
        Assert.Null(((IDataTransfer)data).TryGetFiles());
        var textFile = FilePath("export.txt");
        _transfer.SaveToFile(textFile, [a, b, c], TransferMode.TextFile, Token);
        Assert.Equal(expected, File.ReadAllText(textFile));
    }

    [Fact]
    public async Task MixedSelectionDoesNotSilentlyOmitOrConvertAnyItems()
    {
        var f = ShelfItem.FromPath(CreatePng());
        var t = ShelfItem.FromText("plain text");
        foreach (var mode in Enum.GetValues<TransferMode>())
            await Assert.ThrowsAsync<InvalidOperationException>(() => _transfer.PrepareAsync(null!, [t, f], mode, Token));
        using var paths = await _transfer.PrepareAsync(null!, [f], TransferMode.Paths, Token);
        Assert.Equal(f.Path, ((IDataTransfer)paths).TryGetText());
    }

    [Fact]
    public async Task HandoffCopiesOutliveSession_ExpiredCopiesCleanUp()
    {
        var cache = new ShelfCache(_root.FullName);
        var original = CreatePng();
        var item = cache.CaptureFile(original, Token);
        var first = cache.AttachmentPath(item, Token);
        var second = cache.AttachmentPath(item, Token);
        var note = cache.ExportText("keep me", Token);
        var importedNote = Assert.Single(await _transfer.ReadPathsAsync([note], Token));
        Assert.NotEqual(first, second);
        Assert.Equal(original, cache.AttachmentPath(ShelfItem.FromPath(original), Token));
        var pastedAgain = Assert.Single(await _transfer.ReadPathsAsync([second], Token));
        Assert.True(pastedAgain.IsCached);
        Assert.NotEqual(second, pastedAgain.Path);
        await _transfer.SweepAsync([pastedAgain], Token);
        Assert.False(File.Exists(item.Path));
        CheckPng(first);
        CheckPng(second);
        Assert.Equal("keep me", File.ReadAllText(note));
        File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddHours(-1));
        File.SetLastWriteTimeUtc(note, DateTime.UtcNow.AddHours(-1));
        await _transfer.SweepAsync([pastedAgain], Token);
        Assert.False(File.Exists(first));
        Assert.False(File.Exists(note));
        Assert.Equal("keep me", importedNote.Text);
        CheckPng(pastedAgain.Path!);
        CheckPng(second);
        CheckPng(original);
    }

    [Fact]
    public void SaveImage_ValidatesBeforeReplacingAnyDestinationAndProtectsSource()
    {
        var original = CreatePng();
        var item = ShelfItem.FromImage(original, false);
        var saved = FilePath("saved.png");
        _transfer.SaveToFile(saved, [item], TransferMode.Image, Token);
        CheckPng(saved);
        Assert.Throws<IOException>(() => _transfer.SaveToFile(original, [item], TransferMode.Image, Token));
        var bad = FilePath("bad.png");
        File.WriteAllText(bad, "not an image");
        Assert.Throws<InvalidDataException>(() =>
            _transfer.SaveToFile(saved, [ShelfItem.FromImage(bad, false)], TransferMode.Image, Token));
        Assert.Throws<InvalidOperationException>(() =>
            _transfer.SaveToFile(FilePath("unsupported.jpg"), [item], TransferMode.Image, Token));
        Assert.Empty(Directory.EnumerateFiles(_root.FullName, "*.tmp"));
        CheckPng(original);
        CheckPng(saved);
    }

    [Fact]
    public async Task CancelledOperationsDoNotCreateCacheOrWriteDestinations()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var token = cts.Token;
        var source = CreatePng();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _transfer.ReadCapturedAsync(null, source, null, token));
        Assert.ThrowsAny<OperationCanceledException>(
            () => _transfer.SaveToFile(FilePath("saved.txt"), [ShelfItem.FromText("x")], TransferMode.TextFile, token));
        Assert.Single(_root.GetFiles());
        Assert.Empty(_root.GetDirectories());
    }

    [AvaloniaFact]
    public async Task HeadlessClipboard_SeparateTextAndImageRoundTrips()
    {
        // The test application uses Avalonia.Headless, never the Windows clipboard.
        Assert.IsType<HeadlessApp>(Avalonia.Application.Current);
        var window = new Window();
        try
        {
            await _transfer.CopyAsync(window, [ShelfItem.FromText("二"), ShelfItem.FromText("\t  1")],
                TransferMode.Text, Token);
            var text = Assert.Single(await _transfer.ReadClipboardAsync(window, Token));
            Assert.Equal("二" + Environment.NewLine + "\t  1", text.Text);
            var source = CreatePng();
            await _transfer.CopyAsync(window, [ShelfItem.FromImage(source, false)], TransferMode.Image, Token);
            var image = Assert.Single(await _transfer.ReadClipboardAsync(window, Token));
            Assert.True(image.IsCached);
            await _transfer.CopyAsync(window, [ShelfItem.FromText("next")], TransferMode.Text, Token);
            CheckPng(image.Path!);
            CheckPng(source);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Headless_ReceiveAndSendFileAndFolderInOrder()
    {
        var window = new Window();
        try
        {
            var photo = CreatePng();
            var folder = Directory.CreateDirectory(FilePath("资料夹")).FullName;
            var source = await _transfer.ReadPathsAsync([photo, folder], Token);
            using var data = await _transfer.PrepareAsync(window.StorageProvider, source, TransferMode.Attachments, Token);
            var paths = ((IDataTransfer)data).TryGetFiles()!.Select(item => item.TryGetLocalPath()).ToArray();
            Assert.Equal(new[] { photo, folder }, paths);
            var imported = await _transfer.ReadDropAsync(data, Token);
            Assert.Equal(new[] { ShelfKind.Image, ShelfKind.Folder }, imported.Select(item => item.Kind));
            Assert.Equal(new[] { photo, folder }, imported.Select(item => item.Path));
            Assert.False(imported[0].IsCached);
            CheckPng(photo);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DropBitmapAndClipboardBitmap_StillAvailableAfterProviderReleasesSource()
    {
        using var input = new Bitmap(CreatePng());
        var image = DataTransferItem.Create(DataFormat.Bitmap, input);
        image.SetText("https://example.com/source.png");
        using var payload = new DataTransfer();
        payload.Add(image);
        var drop = _transfer.ReadDropAsync(payload, Token);
        var read = _transfer.ReadClipboardContentAsync(payload, Token);
        input.Dispose();
        var a = Assert.Single(await drop);
        var b = Assert.Single(await read);
        Assert.True(a.IsCached);
        Assert.True(b.IsCached);
        CheckPng(a.Path!);
        CheckPng(b.Path!);
        using var output = await _transfer.PrepareAsync(null!, [a], TransferMode.Image, Token);
        var bitmap = ((IDataTransfer)output).TryGetBitmap();
        Assert.NotNull(bitmap);
        Assert.Equal(7, bitmap.PixelSize.Width);
        Assert.Equal(5, bitmap.PixelSize.Height);
    }

}
