using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MioKit.Shelf.Domain;
using SkiaSharp;

namespace MioKit.Shelf.Transfer;

/// <summary>
/// Only files matching the generated names directly in this directory belong to the
/// shelf. Never delete paths read from a saved session or received from a drag.
/// </summary>
internal sealed class ShelfCache
{
    private readonly string _directory;
    private readonly Lock _sessionGate = new();
    private List<string>? _sessionImages = [];
    private const string Stamp = "yyyyMMdd-HHmmss";
    private static readonly TimeSpan ReaderGrace = TimeSpan.FromMinutes(15);

    public ShelfCache(string pluginDataPath)
    {
        if (!Path.IsPathFullyQualified(pluginDataPath))
            throw new ArgumentException("中转站需要独立的插件数据目录。", nameof(pluginDataPath));
        _directory = Path.Combine(Path.GetFullPath(pluginDataPath), "ShelfCache");
    }

    public bool OwnsImage(string path) => Matches(path, "Screenshot-", ".png");

    public bool IsExport(string path) => Matches(path, "Attachment-", ".png");

    public bool IsTextExport(string path) => Matches(path, "Note-", ".txt");

    public bool IsInsideCache(string path) => path.StartsWith(
        _directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public void BeginSession()
    {
        lock (_sessionGate) _sessionImages = [];
    }

    // If the saved manifest is unreadable, older screenshots may still be referenced.
    // Detach the list before scheduling cleanup so a subsequent start is independent.
    public Task DiscardSessionImagesAsync()
    {
        List<string>? images;
        lock (_sessionGate)
        {
            images = _sessionImages;
            _sessionImages = null;
        }
        if (images is not { Count: > 0 }) return Task.CompletedTask;
        return Task.Run(() =>
        {
            foreach (var path in images)
                if (OwnsImage(path)) TryRemove(path);
        });
    }

    private bool Matches(string path, string prefix, string extension)
    {
        if (!string.Equals(Path.GetDirectoryName(path), _directory, StringComparison.OrdinalIgnoreCase))
            return false;
        var name = Path.GetFileName(path).AsSpan();
        return name.Length == prefix.Length + Stamp.Length + 1 + 32 + extension.Length &&
               name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(extension, StringComparison.Ordinal) &&
               DateTime.TryParseExact(name.Slice(prefix.Length, Stamp.Length), Stamp,
                   CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
               name[prefix.Length + Stamp.Length] == '-' &&
               Guid.TryParseExact(name.Slice(prefix.Length + Stamp.Length + 1, 32), "N", out _) &&
               !IsRedirected(_directory) && !IsRedirected(path);
    }

    private static bool IsRedirected(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    public ShelfItem CaptureFile(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var session = CurrentSession(token);
        using var pixels = new ImagePixels(path);
        return Capture(pixels, token, session);
    }

    public ShelfItem Capture(ImagePixels pixels, CancellationToken token) =>
        Capture(pixels, token, CurrentSession(token));

    private List<string> CurrentSession(CancellationToken token)
    {
        lock (_sessionGate)
            return _sessionImages ?? throw new OperationCanceledException("中转站已关闭。", token);
    }

    private ShelfItem Capture(ImagePixels pixels, CancellationToken token, List<string> session)
    {
        var path = Write("Screenshot", "png", pixels.WritePng, token);
        lock (_sessionGate)
        {
            if (session == _sessionImages)
            {
                session.Add(path);
                return ShelfItem.FromImage(path);
            }
        }

        // A slow encoder may finish after teardown has already detached its list.
        if (OwnsImage(path)) TryRemove(path);
        throw new OperationCanceledException("中转站已关闭。", token);
    }

    // Use an independent handoff file. Readers can open it after the drop returns,
    // even when a user immediately clears the shelf and quits the host.
    public string AttachmentPath(ShelfItem item, CancellationToken token)
    {
        if (!item.IsCached)
            return item.Path!;
        if (!OwnsImage(item.Path!))
            throw new InvalidOperationException("截图缓存路径无效，请重新暂存。");
        return Write("Attachment", "png", output =>
        {
            using var source = File.OpenRead(item.Path!);
            source.CopyTo(output);
        }, token);
    }

    public string ExportText(string text, CancellationToken token) =>
        Write("Note", "txt", stream => stream.Write(Encoding.UTF8.GetBytes(text)), token);

    private string Write(string type, string extension, Action<Stream> write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_directory);
        if (IsRedirected(_directory))
            throw new IOException("缓存目录不可用，请检查插件数据目录。");
        var date = DateTime.Now.ToString(Stamp, CultureInfo.InvariantCulture);
        var path = Path.Combine(_directory, $"{type}-{date}-{Guid.NewGuid():N}.{extension}");
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                write(stream);
                token.ThrowIfCancellationRequested();
            }
            return path;
        }
        catch
        {
            TryRemove(path);
            throw;
        }
    }

    public void Sweep(HashSet<string> retained, CancellationToken token)
    {
        if (!Directory.Exists(_directory) || IsRedirected(_directory))
            return;
        var cutoff = DateTime.UtcNow - ReaderGrace;
        foreach (var path in Directory.EnumerateFiles(_directory))
        {
            token.ThrowIfCancellationRequested();
            if (retained.Contains(path))
                continue;
            if (OwnsImage(path) ||
                ((IsExport(path) || IsTextExport(path)) && File.GetLastWriteTimeUtc(path) < cutoff))
                TryRemove(path);
        }
    }

    private static void TryRemove(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* In use by a reader. Retry on the next sweep. */ }
        catch (UnauthorizedAccessException) { /* Leave inaccessible files alone. */ }
    }
}

/// <summary>Detached copy of an incoming bitmap; no references to the drag provider.</summary>
internal sealed class ImagePixels : ILockedFramebuffer
{
    private readonly SKBitmap _pixels;

    public ImagePixels(Bitmap source)
    {
        _pixels = Allocate(source.PixelSize.Width, source.PixelSize.Height);
        try { source.CopyPixels(this); }
        catch { Dispose(); throw; }
    }

    public ImagePixels(string path)
    {
        using var input = File.OpenRead(path);
        using var codec = SKCodec.Create(input) ?? throw new InvalidDataException("图片无法解码。");
        _pixels = Allocate(codec.Info.Width, codec.Info.Height);
        try
        {
            if (codec.GetPixels(_pixels.Info, Address) != SKCodecResult.Success)
                throw new InvalidDataException("图片数据不完整，请重新复制或另存原图。");
        }
        catch { Dispose(); throw; }
    }

    private static SKBitmap Allocate(int width, int height)
    {
        // Limit peak memory before allocating a full-resolution 32-bit framebuffer.
        if (width < 1 || height < 1 || (long)width * height > 64L * 1024 * 1024)
            throw new InvalidDataException("图片尺寸过大或无效，请改为暂存图片文件。");
        return new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
    }

    public void WritePng(Stream output)
    {
        if (!_pixels.Encode(output, SKEncodedImageFormat.Png, 100))
            throw new IOException("无法保存 PNG 图片。");
    }

    public Bitmap ToBitmap() => new(Format, AlphaFormat, Address, Size, Dpi, RowBytes);
    public IntPtr Address => _pixels.GetPixels();
    public PixelSize Size => new(_pixels.Width, _pixels.Height);
    public int RowBytes => _pixels.RowBytes;
    public PixelFormat Format => PixelFormat.Bgra8888;
    public AlphaFormat AlphaFormat => AlphaFormat.Premul;
    public Vector Dpi => new(96, 96);
    public void Dispose() => _pixels.Dispose();
}
