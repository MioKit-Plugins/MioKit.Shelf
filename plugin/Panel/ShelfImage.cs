using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;

namespace MioKit.Shelf.Panel;

/// <summary>Decodes only while visible in the visual tree. A recycled row never inherits a stale image.</summary>
public sealed class ShelfImage : Image
{
    private static readonly SemaphoreSlim DecodeSlots = new(2);
    public static readonly StyledProperty<string?> SourcePathProperty =
        AvaloniaProperty.Register<ShelfImage, string?>(nameof(SourcePath));
    public static readonly DirectProperty<ShelfImage, string> DimensionsProperty =
        AvaloniaProperty.RegisterDirect<ShelfImage, string>(nameof(Dimensions), image => image.Dimensions);
    public static readonly DirectProperty<ShelfImage, bool> FailedProperty =
        AvaloniaProperty.RegisterDirect<ShelfImage, bool>(nameof(Failed), image => image.Failed);

    private CancellationTokenSource? _pending;
    private Bitmap? _bitmap;
    private string _dimensions = "";
    private bool _failed;

    public int MaxEdge { get; set; } = 2048;
    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }
    public bool Failed => _failed;
    public string Dimensions => _dimensions;
    public string? SourcePath
    {
        get => GetValue(SourcePathProperty);
        set => SetValue(SourcePathProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourcePathProperty) Reload();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Reload();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Release();
        base.OnDetachedFromVisualTree(e);
    }

    private void Release()
    {
        _pending?.Cancel();
        _pending = null;
        Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
        PixelWidth = PixelHeight = 0;
        SetAndRaise(FailedProperty, ref _failed, false);
        SetAndRaise(DimensionsProperty, ref _dimensions, "");
    }

    private void Reload()
    {
        Release();
        if (this.IsAttachedToVisualTree() && SourcePath is { Length: > 0 } path)
            _ = LoadAsync(path, MaxEdge, _pending = new CancellationTokenSource());
    }

    private async Task LoadAsync(string path, int limit, CancellationTokenSource request)
    {
        try
        {
            var token = request.Token;
            var loaded = await Task.Run(async () =>
            {
                await DecodeSlots.WaitAsync(token).ConfigureAwait(false);
                try { return Decode(path, limit, token); }
                finally { DecodeSlots.Release(); }
            }, token);
            if (request.IsCancellationRequested)
            {
                loaded.Image.Dispose();
                return;
            }
            _bitmap = loaded.Image;
            PixelWidth = loaded.Width;
            PixelHeight = loaded.Height;
            Source = _bitmap;
            SetAndRaise(DimensionsProperty, ref _dimensions, $"{PixelWidth} × {PixelHeight}");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception) when (!request.IsCancellationRequested)
        {
            SetAndRaise(FailedProperty, ref _failed, true);
            SetAndRaise(DimensionsProperty, ref _dimensions, "无法预览图片");
        }
        catch (Exception) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_pending, request)) _pending = null;
            request.Dispose();
        }
    }

    private static (Bitmap Image, int Width, int Height) Decode(string path, int limit, CancellationToken token)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException();
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width <= 0 || height <= 0 || (long)width * height > 80_000_000)
            throw new InvalidDataException();
        token.ThrowIfCancellationRequested();
        stream.Position = 0;
        var bitmap = Math.Max(width, height) <= limit
            ? new Bitmap(stream)
            : width >= height ? Bitmap.DecodeToWidth(stream, limit) : Bitmap.DecodeToHeight(stream, limit);
        return (bitmap ?? throw new InvalidDataException(), width, height);
    }
}
