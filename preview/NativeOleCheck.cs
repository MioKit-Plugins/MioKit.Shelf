using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using MicroCom.Runtime;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Transfer;
using SkiaSharp;
using Vanara.PInvoke;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Shelf.Preview;

/// <summary>
/// Exercise the Windows OLE serialization boundary in memory. Never call OleSetClipboard,
/// start a system drag, move the pointer or send input to another process.
/// </summary>
internal static class NativeOleCheck
{
    private const short BitmapFormat = 2, Dib = 8, UnicodeText = 13, FileDrop = 15, DibV5 = 17;

    public static async Task RunAsync(TopLevel owner, string root, CancellationToken token)
    {
        var transfer = new ShelfTransfer(root);
        var provider = owner.StorageProvider;
        const string message = "  暂存 🧪\r\n\t下一行";
        using var text = await transfer.PrepareAsync(provider, [ShelfItem.FromText(message)], TransferMode.Text, token);
        Inspect(text, ole =>
        {
            var bytes = ReadGlobal(ole, UnicodeText);
            Require(Encoding.Unicode.GetString(bytes).TrimEnd('\0') == message, "CF_UNICODETEXT content");
        });

        var folder = Directory.CreateDirectory(Path.Combine(root, "原生格式 测试 #1"));
        var path = Path.Combine(folder.FullName, "附件 #1.png");
        using (var bitmap = new SKBitmap(8, 3))
        using (var output = File.Create(path))
        {
            bitmap.Erase(SKColors.SteelBlue);
            bitmap.SetPixel(0, 0, SKColors.Red);
            Require(bitmap.Encode(output, SKEncodedImageFormat.Png, 100), "fixture PNG encoding");
        }

        var items = await transfer.ReadPathsAsync([path, folder.FullName], token);
        using var files = await transfer.PrepareAsync(provider, items, TransferMode.Attachments, token);
        Inspect(files, ole =>
        {
            // DROPFILES.pFiles is the byte offset to a double-NUL-terminated list.
            var drop = ReadGlobal(ole, FileDrop);
            Require(drop.Length >= 20 && BitConverter.ToInt32(drop, 16) != 0, "CF_HDROP Unicode header");
            var start = BitConverter.ToInt32(drop, 0);
            Require(start >= 20 && start < drop.Length, "CF_HDROP offset");
            var names = Encoding.Unicode.GetString(drop.AsSpan(start));
            Require(names.StartsWith($"{path}\0{folder.FullName}\0\0", StringComparison.Ordinal),
                "CF_HDROP file and folder order");
        });

        using var image = await transfer.PrepareAsync(provider, [items[0]], TransferMode.Image, token);
        Inspect(image, ole =>
        {
            foreach (var format in new[] { Dib, DibV5 })
            {
                var bytes = ReadGlobal(ole, format);
                var header = format == Dib ? 40 : 124;
                Require(bytes.Length >= header + 8 * 3 * 4 && BitConverter.ToInt32(bytes) == header &&
                        BitConverter.ToInt32(bytes, 4) == 8 && BitConverter.ToUInt16(bytes, 14) == 32,
                    $"DIB format {format} header");
                var height = BitConverter.ToInt32(bytes, 8);
                Require(height is 3 or -3, $"DIB format {format} height");
                var top = header + (height > 0 ? 2 * 8 * 4 : 0);
                Require((BitConverter.ToUInt32(bytes, top) & 0xFFFFFF) == 0xFF0000 &&
                        (BitConverter.ToUInt32(bytes, top + 4) & 0xFFFFFF) == 0x4682B4,
                    $"DIB format {format} pixel order and color");
            }
            var medium = ReadMedium(ole, BitmapFormat, TYMED.TYMED_GDI);
            try
            {
                var info = Gdi32.GetObject<Gdi32.BITMAP>(new HBITMAP(medium.unionmember));
                Require(info.bmWidth == 8 && info.bmHeight == 3, "CF_BITMAP dimensions");
            }
            finally { Ole32.ReleaseStgMedium(in medium); }
        });
    }

    // Avalonia.Win32 12.2.1 does not publish its managed -> OLE adapter. Keep this
    // single, version-sensitive lookup in the optional --verify executable. All
    // receiving code below consumes the public COM IDataObject, just like a target app.
    private static void Inspect(IDataTransfer source, Action<IDataObject> read)
    {
        var backend = typeof(Win32PlatformOptions).Assembly;
        var type = backend.GetType("Avalonia.Win32.DataTransferToOleDataObjectWrapper");
        var constructor = type?.GetConstructor([typeof(IDataTransfer)]);
        var contract = type?.GetInterface("Avalonia.Win32.Win32Com.IDataObject");
        var leaseMethod = typeof(MicroComRuntime).GetMethod(nameof(MicroComRuntime.LeaseNativePointerForCall));
        if (constructor == null || contract == null || leaseMethod == null)
            throw new NotSupportedException($"Avalonia.Win32 {backend.GetName().Version} changed its OLE bridge. " +
                "Update NativeOleCheck (last verified against 12.2.1).");

        using var adapter = (IDisposable)constructor.Invoke([source]);
        using var lease = (MicroComRuntime.LeasedNativePointerForCall)leaseMethod.MakeGenericMethod(contract)
            .Invoke(null, [adapter])!;
        var receiver = (IDataObject)Marshal.GetUniqueObjectForIUnknown(lease.IntPtr);
        try { read(receiver); }
        finally { Marshal.FinalReleaseComObject(receiver); }
    }

    private static STGMEDIUM ReadMedium(IDataObject ole, short id, TYMED type)
    {
        var format = new FORMATETC { cfFormat = id, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = type };
        Require(ole.QueryGetData(ref format) == 0, $"format {id} unavailable");
        ole.GetData(ref format, out var medium);
        if (medium.tymed == type && medium.unionmember != IntPtr.Zero)
            return medium;
        Ole32.ReleaseStgMedium(in medium);
        throw new InvalidOperationException($"OLE format {id} returned no usable data.");
    }

    private static byte[] ReadGlobal(IDataObject ole, short id)
    {
        var medium = ReadMedium(ole, id, TYMED.TYMED_HGLOBAL);
        try
        {
            var handle = new Kernel32.HGLOBAL(medium.unionmember);
            long size = Kernel32.GlobalSize(handle);
            Require(size is > 0 and <= 1024 * 1024, $"format {id} unexpected size");
            var data = new byte[(int)size];
            var memory = Kernel32.GlobalLock(handle);
            Require(memory != IntPtr.Zero, $"format {id} inaccessible memory");
            try { Marshal.Copy(memory, data, 0, data.Length); }
            finally { Kernel32.GlobalUnlock(handle); }
            return data;
        }
        finally { Ole32.ReleaseStgMedium(in medium); }
    }

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException($"Native OLE check failed — {detail}");
    }
}
