using System.Text.Json;
using MioKit.Shelf.Domain;

namespace MioKit.Shelf.Storage;

internal sealed record ShelfSettings(
    bool ShowHandle = true, bool Restore = false, bool KeepOpen = false, bool Shake = false,
    bool LeftEdge = false, double EdgeRatio = 0.48, string? Screen = null)
{
    public ShelfSettings Normalize() => this with { EdgeRatio = Math.Clamp(EdgeRatio, 0d, 1d) };
}

internal sealed record StoredShelf(ShelfSettings Settings, ShelfSnapshot? Session, int Version = 1);

/// <summary>One local file. Opting out replaces the entire snapshot with preferences only.</summary>
internal sealed class ShelfStore(string directory)
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private readonly string _path = Path.Combine(directory, "shelf.json");
    private readonly SemaphoreSlim _gate = new(1);

    public async Task<StoredShelf> LoadAsync(Func<string, bool> isCacheImage, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await using var input = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read,
                16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (input.Length > MaxBytes)
                throw new InvalidDataException("中转站记录过大，未自动载入。");
            var data = await JsonSerializer.DeserializeAsync<StoredShelf>(input, cancellationToken: token).ConfigureAwait(false);
            if (data is not { Version: 1, Settings: not null })
                throw new InvalidDataException("中转站记录的版本或格式无效。");

            var state = data.Settings.Restore ? data.Session : null;
            if (state != null)
            {
                var validation = new ShelfSession();
                validation.Restore(state);
                foreach (var item in validation.RetainedItems())
                    if (item.IsCached && !isCacheImage(item.Path!))
                        throw new InvalidDataException("中转站记录含有无效缓存引用。");
            }
            return new StoredShelf(data.Settings.Normalize(), state);
        }
        catch (FileNotFoundException) { return new(new(), null); }
        catch (DirectoryNotFoundException) { return new(new(), null); }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(ShelfSettings settings, ShelfSnapshot? session, CancellationToken token)
    {
        var data = new StoredShelf(settings.Normalize(), settings.Restore ? session : null);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             16384, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(output, data, cancellationToken: token).ConfigureAwait(false);
                if (output.Length > MaxBytes)
                    throw new InvalidDataException("本地记录超过 32 MB，请减少暂存文字后再保存。");
                await output.FlushAsync(token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            File.Move(tmp, _path, overwrite: true);
        }
        finally
        {
            try { File.Delete(tmp); }
            finally { _gate.Release(); }
        }
    }
}
