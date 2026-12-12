using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using MioKit.Shelf.Domain;
using Vanara.PInvoke;

namespace MioKit.Shelf.Transfer;

public sealed partial class ShelfTransfer
{
    public Task LocateAsync(ShelfItem item, CancellationToken token = default) => Task.Run(() =>
    {
        if (item.Path is null)
            throw new InvalidOperationException("文字没有文件位置。");
        EnsureAvailable([item], token);
        // Select the entry in Explorer without executing the file or parsing it as a command.
        Ole32.CoInitializeEx(IntPtr.Zero, Ole32.COINIT.COINIT_MULTITHREADED).ThrowIfFailed();
        try
        {
            Shell32.SHParseDisplayName(item.Path, null, out var id, 0, IntPtr.Zero).ThrowIfFailed();
            using (id)
            {
                token.ThrowIfCancellationRequested();
                Shell32.SHOpenFolderAndSelectItems(id, 0, null, 0).ThrowIfFailed();
            }
        }
        finally
        {
            Ole32.CoUninitialize();
        }
    }, token);

    public async Task CopyAsync(TopLevel owner, IReadOnlyList<ShelfItem> items, TransferMode mode,
        CancellationToken token = default)
    {
        var clipboard = Clipboard(owner);
        var data = await PrepareAsync(owner.StorageProvider, items, mode, token);
        // IClipboard takes ownership of the transfer and disposes it when replaced.
        await clipboard.SetDataAsync(data);
    }

    public async Task<DragDropEffects> DragAsync(TopLevel owner, PointerPressedEventArgs press,
        IReadOnlyList<ShelfItem> items, TransferMode mode, CancellationToken token = default)
    {
        if (IsDragging)
            return DragDropEffects.None;
        IsDragging = true;
        try
        {
            var data = await PrepareAsync(owner.StorageProvider, items, mode, token);
            // Only Copy is advertised. Nothing in this method mutates the board.
            return await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy);
        }
        finally
        {
            IsDragging = false;
        }
    }

    private static void Validate(IReadOnlyList<ShelfItem> items, TransferMode mode)
    {
        if (items.Count == 0)
            throw new InvalidOperationException("请先选择要取用的条目。");
        var valid = mode switch
        {
            TransferMode.Text or TransferMode.TextFile => items.All(i => i.Kind == ShelfKind.Text),
            TransferMode.Attachments or TransferMode.Paths => items.All(i => i.Kind != ShelfKind.Text),
            TransferMode.Image => items.Count == 1 && items[0].Kind == ShelfKind.Image,
            _ => false
        };
        if (!valid)
            throw new InvalidOperationException("请分别取用文字和附件，复制图片时请单选一张。");
    }

    internal async Task<TransferData> PrepareAsync(IStorageProvider provider, IReadOnlyList<ShelfItem> items,
        TransferMode mode, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var selected = items.ToArray();
        Validate(selected, mode);
        var data = new TransferData();
        try
        {
            switch (mode)
            {
                case TransferMode.Text:
                    data.AddText(new ShelfPlan(selected).MergedText);
                    break;
                case TransferMode.Paths:
                    data.AddText(string.Join(Environment.NewLine, selected.Select(item => item.Path)));
                    break;
                case TransferMode.Image:
                    var bitmap = await Task.Run(() =>
                    {
                        EnsureAvailable(selected, token);
                        using var pixels = new ImagePixels(selected[0].Path!);
                        token.ThrowIfCancellationRequested();
                        return pixels.ToBitmap();
                    }, token);
                    data.AddBitmap(bitmap);
                    break;
                case TransferMode.TextFile:
                    var path = await Task.Run(() => _cache.ExportText(new ShelfPlan(selected).MergedText, token), token);
                    var textFile = await provider.TryGetFileFromPathAsync(path)
                        ?? throw new IOException("无法读取临时文本文件。");
                    data.AddFile(textFile);
                    break;
                case TransferMode.Attachments:
                    var paths = await Task.Run(() =>
                    {
                        // Fail the whole selection before preparing any handoff copies.
                        EnsureAvailable(selected, token);
                        return selected.Select(i => _cache.AttachmentPath(i, token)).ToArray();
                    }, token).WaitAsync(token);
                    for (var index = 0; index < selected.Length; index++)
                    {
                        token.ThrowIfCancellationRequested();
                        var item = selected[index];
                        IStorageItem? entry = item.Kind == ShelfKind.Folder
                            ? await provider.TryGetFolderFromPathAsync(paths[index])
                            : await provider.TryGetFileFromPathAsync(paths[index]);
                        data.AddFile(entry ?? throw new MissingItemsException([item]));
                    }
                    break;
            }
            token.ThrowIfCancellationRequested();
            return data;
        }
        catch
        {
            data.Dispose();
            throw;
        }
    }

    public async Task<bool> SaveAsAsync(TopLevel owner, IReadOnlyList<ShelfItem> items, TransferMode mode,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var selected = items.ToArray();
        Validate(selected, mode);
        var extension = ExtensionFor(mode);
        using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = mode == TransferMode.Image ? "另存图片" : "导出文本",
            SuggestedFileName = $"{(mode == TransferMode.Image ? "截图" : "暂存文本")}-{DateTime.Now:yyyyMMdd-HHmmss}.{extension}",
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = [$"*.{extension}"] }],
            ShowOverwritePrompt = true
        });
        if (file is null)
            return false;
        var destination = file.TryGetLocalPath() ?? throw new IOException("请选择本地保存位置。");
        await Task.Run(() => SaveToFile(destination, selected, mode, token), token);
        return true;
    }

    private static string ExtensionFor(TransferMode mode) => mode switch
    {
        TransferMode.Image => "png",
        TransferMode.TextFile => "txt",
        _ => throw new InvalidOperationException("仅支持另存 PNG 图片或 TXT 文本。")
    };

    // SaveFilePicker confirms overwrites. Finish encoding to a new sibling file first,
    // so cancellation or a decoding error cannot truncate an existing destination.
    internal void SaveToFile(string destination, IReadOnlyList<ShelfItem> items, TransferMode mode,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Validate(items, mode);
        var full = Path.GetFullPath(destination);
        if (!Path.GetExtension(full).Equals("." + ExtensionFor(mode), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("扩展名与导出类型不符。");
        if (items.Any(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase)) ||
            _cache.OwnsImage(full) || _cache.IsExport(full))
            throw new IOException("请另选保存位置，避免覆盖原件或中转站缓存。");

        var tmp = Path.Combine(Path.GetDirectoryName(full)!, $".shelf-{Guid.NewGuid():N}.tmp");
        var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                if (mode == TransferMode.Image)
                {
                    EnsureAvailable(items, token);
                    using var pixels = new ImagePixels(items[0].Path!);
                    pixels.WritePng(output);
                }
                else
                    output.Write(Encoding.UTF8.GetBytes(new ShelfPlan(items).MergedText));
            }
            token.ThrowIfCancellationRequested();
            File.Move(tmp, full, overwrite: true);
        }
        catch
        {
            File.Delete(tmp);
            throw;
        }
    }
}

/// <summary>Keep native bitmaps and storage objects alive for deferred reads by the receiver.</summary>
internal sealed class TransferData : IDataTransfer, IAsyncDataTransfer
{
    private readonly DataTransfer _data = new();
    private readonly List<IDisposable> _resources = [];

    public IReadOnlyList<DataFormat> Formats => _data.Formats;
    IReadOnlyList<IDataTransferItem> IDataTransfer.Items => _data.Items;
    IReadOnlyList<IAsyncDataTransferItem> IAsyncDataTransfer.Items => _data.Items;

    public void AddText(string text) => _data.Add(DataTransferItem.CreateText(text));

    public void AddBitmap(Avalonia.Media.Imaging.Bitmap bitmap)
    {
        _resources.Add(bitmap);
        _data.Add(DataTransferItem.Create(DataFormat.Bitmap, bitmap));
    }

    public void AddFile(IStorageItem item)
    {
        _resources.Add(item);
        _data.Add(DataTransferItem.CreateFile(item));
    }

    public void Dispose()
    {
        foreach (var resource in _resources)
            resource.Dispose();
        _resources.Clear();
    }
}
