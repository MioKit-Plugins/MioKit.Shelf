using System.Text.Json;
using System.Text.Json.Serialization;
using MioKit.Shelf.Domain;

namespace MioKit.Shelf.Storage;

internal sealed record ShelfSettings(
    bool ShowHandle = true, [property: JsonRequired] bool Restore = false, bool KeepOpen = false, bool Shake = false,
    bool LeftEdge = false, double EdgeRatio = 0.48, string? Screen = null,
    int? ScreenX = null, int? ScreenY = null)
{
    public ShelfSettings Normalize() => this with { EdgeRatio = Math.Clamp(EdgeRatio, 0d, 1d) };
}

internal sealed record StoredShelf(ShelfSettings Settings, ShelfSnapshot? Session, [property: JsonRequired] int Version = 1);

/// <summary>One local file. Opting out replaces the entire snapshot with preferences only.</summary>
internal sealed class ShelfStore(string directory)
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };
    private readonly string _path = Path.Combine(directory, "shelf.json");
    private readonly SemaphoreSlim _gate = new(1);

    public async Task<StoredShelf> LoadAsync(Func<string, bool> isCacheImage, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await using var input = OpenExisting();
            if (input == null) return new(new(), null);
            if (input.Length > MaxBytes)
                throw new InvalidDataException("中转站记录过大，未自动载入。");
            var data = await JsonSerializer.DeserializeAsync<StoredShelf>(input, ReadOptions, token).ConfigureAwait(false);
            return Validate(data, isCacheImage);
        }
        finally { _gate.Release(); }
    }

    private FileStream? OpenExisting()
    {
        try
        {
            return new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read,
                16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    // A successful load authorizes sweeping unreferenced images. Never interpret a
    // partial record or a contradictory restore flag as a deliberate empty shelf.
    private static StoredShelf Validate(StoredShelf? data, Func<string, bool>? isCacheImage = null)
    {
        if (data is not { Version: 1, Settings: not null } || data.Settings.Restore != (data.Session != null))
            throw new InvalidDataException("中转站记录的版本或格式无效。");
        if (data.Session != null)
        {
            var validation = new ShelfSession();
            try { validation.Restore(data.Session); }
            catch (ArgumentException error) { throw new InvalidDataException("中转站记录不完整。", error); }
            if (isCacheImage != null)
                foreach (var item in validation.RetainedItems())
                    if (item.Path is { } path && item.IsCached != isCacheImage(path))
                        throw new InvalidDataException("中转站记录含有无效缓存引用。");
        }
        return data with { Settings = data.Settings.Normalize() };
    }

    public async Task SaveAsync(ShelfSettings settings, ShelfSnapshot? session, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var data = Validate(new StoredShelf(settings, settings.Restore ? session : null));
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
