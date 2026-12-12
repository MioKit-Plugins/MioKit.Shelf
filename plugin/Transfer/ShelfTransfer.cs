using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using MioKit.Shelf.Domain;

namespace MioKit.Shelf.Transfer;

public sealed class MissingItemsException(IReadOnlyList<ShelfItem> missing)
    : IOException($"有 {missing.Count} 项已失效或暂时无法访问，未完成取用。")
{
    public IReadOnlyList<ShelfItem> Missing { get; } = missing;
}

public enum TransferMode { Text, Paths, Attachments, Image, TextFile }

/// <summary>Instance scoped to one plugin. The source of a transfer is never moved or deleted.</summary>
public sealed partial class ShelfTransfer(string pluginDataPath)
{
    private readonly ShelfCache _cache = new(pluginDataPath);
    private static readonly HashSet<string> ImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico", ".avif"
    };

    public bool IsDragging { get; private set; }

    public bool OwnsCachedImage(string path) => _cache.OwnsImage(path);

    internal void BeginSession() => _cache.BeginSession();

    internal Task DiscardSessionImagesAsync() => _cache.DiscardSessionImagesAsync();

    public Task SweepAsync(IEnumerable<ShelfItem> retained, CancellationToken token = default)
    {
        var paths = retained.Where(item => item.IsCached).Select(item => item.Path!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Task.Run(() => _cache.Sweep(paths, token), token);
    }

    public bool CanDrop(IDataTransfer data) => !IsDragging &&
        (data.Contains(DataFormat.File) || data.Contains(DataFormat.Bitmap) || data.Contains(DataFormat.Text));

    // OLE releases the source as soon as the synchronous Drop callback returns. Take
    // the paths, pixels or string now. Disk I/O and PNG compression run off the UI thread.
    public Task<IReadOnlyList<ShelfItem>> ReadDropAsync(IDataTransfer data, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (IsDragging)
            return Task.FromResult<IReadOnlyList<ShelfItem>>([]);
        if (data.TryGetFiles() is { Length: > 0 } files)
        {
            var paths = LocalPaths(files);
            if (ShouldDetachImage(paths) && data.TryGetBitmap() is { } pixels)
                return CaptureBitmapAsync(pixels, token);
            return ReadPathsAsync(paths, token);
        }
        if (data.TryGetBitmap() is { } bitmap)
            return CaptureBitmapAsync(bitmap, token);
        return Task.FromResult(ReadText(data.TryGetText()));
    }

    public async Task<IReadOnlyList<ShelfItem>> ReadClipboardAsync(TopLevel owner, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return await ReadClipboardContentAsync(await Clipboard(owner).TryGetDataAsync(), token);
    }

    internal async Task<IReadOnlyList<ShelfItem>> ReadClipboardContentAsync(IAsyncDataTransfer? data, CancellationToken token)
    {
        Task<IReadOnlyList<ShelfItem>> result;
        using (data)
        {
            if (data is null)
                throw new InvalidOperationException("剪贴板为空或暂时不可用。");
            token.ThrowIfCancellationRequested();
            if (await data.TryGetFilesAsync() is { Length: > 0 } files)
            {
                var paths = LocalPaths(files);
                result = ShouldDetachImage(paths) && await data.TryGetBitmapAsync() is { } image
                    ? CaptureBitmapAsync(image, token)
                    : ReadPathsAsync(paths, token);
            }
            else if (await data.TryGetBitmapAsync() is { } bitmap)
                result = CaptureBitmapAsync(bitmap, token);
            else
            {
                var text = await data.TryGetTextAsync();
                token.ThrowIfCancellationRequested();
                return ReadText(text);
            }
        }

        // Let the clipboard go before awaiting a slow disk or network location.
        return await result;
    }

    private static IClipboard Clipboard(TopLevel owner) =>
        owner.Clipboard ?? throw new InvalidOperationException("当前窗口无法访问剪贴板。");

    private static string[] LocalPaths(IEnumerable<IStorageItem> files) =>
        files.Select(file => file.TryGetLocalPath() ??
            throw new InvalidOperationException("来源没有可用的文件路径，请先另存文件，再加入中转站。")).ToArray();

    // Some IMEs replace the file backing the clipboard on the very next copy.
    // A plain image file dropped from Explorer still remains a reference.
    private static bool IsClipboardScratchImage(string path) =>
        ImageTypes.Contains(Path.GetExtension(path)) &&
        path.Contains(@"\ClipboardTmp\", StringComparison.OrdinalIgnoreCase);

    private static bool ShouldDetachImage(IReadOnlyList<string> paths, string? imagePath = null) =>
        paths.Count == 1 && (IsClipboardScratchImage(paths[0]) ||
            string.Equals(paths[0], imagePath, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<ShelfItem> ReadText(string? text) =>
        !string.IsNullOrEmpty(text) ? [ShelfItem.FromText(text)] :
            throw new InvalidOperationException("没有可暂存的文件、图片或纯文本。附件请先另存或解压。");

    public Task<IReadOnlyList<ShelfItem>> ReadSnapshotAsync(
        InvocationSnapshot? snapshot, bool selectedFiles, CancellationToken token = default)
    {
        if (selectedFiles)
            return ReadExplorerAsync(snapshot?.Explorer, token);
        var clip = snapshot?.Clipboard;
        return ReadCapturedAsync(clip?.Files, clip?.Image?.TempFilePath, clip?.Text, token);
    }

    internal Task<IReadOnlyList<ShelfItem>> ReadExplorerAsync(ExplorerContext? explorer, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (explorer?.ExplorerWindowSource is not { } windows ||
            (uint)explorer.ActiveIndex >= (uint)windows.Count ||
            windows[explorer.ActiveIndex].SelectedPaths is not { Count: > 0 } paths)
            throw new InvalidOperationException("请先在资源管理器中选中文件或文件夹。");
        return ReadPathsAsync(paths, token);
    }

    internal Task<IReadOnlyList<ShelfItem>> ReadCapturedAsync(
        IReadOnlyList<string>? files, string? imagePath, string? text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(imagePath) && (files is not { Count: > 0 } || ShouldDetachImage(files, imagePath)))
            return Task.Run<IReadOnlyList<ShelfItem>>(() => [_cache.CaptureFile(imagePath, token)], token);
        if (files is { Count: > 0 })
            return ReadPathsAsync(files, token);
        if (string.IsNullOrEmpty(text))
            throw new InvalidOperationException("未取得剪贴板内容，请重新复制或在面板按 Ctrl+V。");
        return Task.FromResult(ReadText(text));
    }

    private async Task<IReadOnlyList<ShelfItem>> CaptureBitmapAsync(Bitmap bitmap, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var capture = new ImagePixels(bitmap);
        return await Task.Run<IReadOnlyList<ShelfItem>>(() => [_cache.Capture(capture, token)], token);
    }

    public Task<IReadOnlyList<ShelfItem>> ReadPathsAsync(IEnumerable<string> paths, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var input = paths.ToArray();
        if (input.Length == 0)
            throw new InvalidOperationException("没有选中任何文件。");

        return Task.Run<IReadOnlyList<ShelfItem>>(() =>
        {
            var items = new List<ShelfItem>(input.Length);
            foreach (var path in input)
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                    throw new InvalidOperationException("需要完整的文件路径，请先另存文件。");

                var full = Path.GetFullPath(path);
                if (IsArchiveScratchFile(full))
                    throw new InvalidOperationException("压缩包提供的是临时路径，请先解压后加入中转站。");
                if (_cache.OwnsImage(full))
                    items.Add(ShelfItem.FromImage(full));
                else if (_cache.IsExport(full) || IsClipboardScratchImage(full))
                    items.Add(_cache.CaptureFile(full, token));
                else if (_cache.IsTextExport(full))
                    items.Add(ShelfItem.FromText(File.ReadAllText(full)));
                else
                    items.Add(ShelfItem.FromPath(full, Directory.Exists(full), ImageTypes.Contains(Path.GetExtension(full))));
            }
            EnsureAvailable(items, token);
            return items;
        }, token).WaitAsync(token);
    }

    private static bool IsArchiveScratchFile(string full)
    {
        // Known short-lived extraction directories. A regular file in %TEMP%
        // remains a reference, including files explicitly saved there by users.
        var temp = Path.GetTempPath();
        if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase))
            return false;
        var relative = full.AsSpan(temp.Length);
        return relative.Contains(Path.DirectorySeparatorChar) &&
               (relative.StartsWith("7zO", StringComparison.OrdinalIgnoreCase) ||
                relative.StartsWith("Rar$", StringComparison.OrdinalIgnoreCase));
    }

    public Task<IReadOnlyList<ShelfItem>> MissingAsync(IEnumerable<ShelfItem> items, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var input = items.ToArray();
        return Task.Run(() => FindMissing(input, token), token).WaitAsync(token);
    }

    private void EnsureAvailable(IEnumerable<ShelfItem> items, CancellationToken token)
    {
        var missing = FindMissing(items, token);
        if (missing.Count > 0)
            throw new MissingItemsException(missing);
    }

    private IReadOnlyList<ShelfItem> FindMissing(IEnumerable<ShelfItem> items, CancellationToken token)
    {
        var missing = new List<ShelfItem>();
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            if (item.Kind == ShelfKind.Text)
                continue;
            if (item.IsCached && !_cache.OwnsImage(item.Path!) ||
                !(item.Kind == ShelfKind.Folder ? Directory.Exists(item.Path) : File.Exists(item.Path)))
                missing.Add(item);
        }
        token.ThrowIfCancellationRequested();
        return missing;
    }
}
