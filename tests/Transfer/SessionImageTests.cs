using MioKit.Shelf.Transfer;
using SkiaSharp;

namespace MioKit.Shelf.Tests.Transfer;

public sealed class SessionImageTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("Shelf-Session-");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string CreateSource()
    {
        var path = Path.Combine(_root.FullName, "original.png");
        using var pixels = new SKBitmap(3, 4);
        pixels.Erase(SKColors.SeaGreen);
        using var stream = File.Create(path);
        Assert.True(pixels.Encode(stream, SKEncodedImageFormat.Png, 100));
        return path;
    }

    [Fact]
    public async Task DamagedManifestCleanupKeepsPreviousScreenshotsEvenIfReadded()
    {
        var source = CreateSource();
        var transfer = new ShelfTransfer(_root.FullName);
        transfer.BeginSession();
        var saved = Assert.Single(await transfer.ReadCapturedAsync(null, source, null, Token));

        transfer.BeginSession();
        var imported = Assert.Single(await transfer.ReadPathsAsync([saved.Path!], Token));
        Assert.Equal(saved.Path, imported.Path);
        var current = Assert.Single(await transfer.ReadCapturedAsync(null, source, null, Token));
        await transfer.DiscardSessionImagesAsync();
        await transfer.DiscardSessionImagesAsync();

        Assert.True(File.Exists(source));
        Assert.True(File.Exists(saved.Path));
        Assert.False(File.Exists(current.Path));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => transfer.ReadCapturedAsync(null, source, null, Token));
    }

    [Fact]
    public async Task ConcurrentCapturesAreIsolatedFromHandoffFilesAndTheNextStart()
    {
        var source = CreateSource();
        var cache = new ShelfCache(_root.FullName);
        cache.BeginSession();
        var captures = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => cache.CaptureFile(source, Token), Token)));
        var attachment = cache.AttachmentPath(captures[0], Token);
        var note = cache.ExportText("交付副本", Token);

        var cleanup = cache.DiscardSessionImagesAsync();
        cache.BeginSession();
        var next = cache.CaptureFile(source, Token);
        await cleanup;

        Assert.All(captures, item => Assert.False(File.Exists(item.Path)));
        Assert.True(File.Exists(next.Path));
        Assert.True(File.Exists(attachment));
        Assert.Equal("交付副本", await File.ReadAllTextAsync(note, Token));
        await cache.DiscardSessionImagesAsync();
        Assert.False(File.Exists(next.Path));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
