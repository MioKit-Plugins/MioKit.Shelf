using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Lucide.Avalonia;
using MioKit.Shelf.Domain;

namespace MioKit.Shelf.Panel;

public sealed partial class ShelfRow : ObservableObject
{
    public ShelfRow(ShelfItem item, int groupSize)
    {
        Item = item;
        Title = item.DisplayName;
        if (item.IsCached)
        {
            var id = item.Id.ToString("N")[..5];
            const string prefix = "Screenshot-";
            const string stamp = "yyyyMMdd-HHmmss";
            if (Title.StartsWith(prefix, StringComparison.Ordinal) && Title.Length >= prefix.Length + stamp.Length &&
                DateTime.TryParseExact(Title.AsSpan(prefix.Length, stamp.Length), stamp,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                Title = $"截图 {time:HH:mm:ss} · {id}";
                Detail = $"剪贴板图片 · {time:MM 月 dd 日}";
            }
            else
            {
                Title = $"剪贴板图片 · {id}";
                Detail = "本地缓存";
            }
        }
        else if (IsExternal)
        {
            Detail = CompactFolder(Path.GetDirectoryName(item.Path!) ?? item.Path!);
        }
        else Detail = TextDetail(item.Text!);
        ListTitle = item.IsCached && Title.Contains('·') ? Title[..Title.IndexOf('·')].TrimEnd() : Title;
        GroupLabel = groupSize > 1 ? $"{groupSize} 项" : "";
    }

    private static string TextDetail(string text)
    {
        // A second line is more informative than the length of a multi-line note.
        var content = text.AsSpan().TrimStart();
        var end = content.IndexOfAny('\r', '\n');
        if (end >= 0)
        {
            var next = content[end..].TrimStart();
            var lineBreak = next.IndexOfAny('\r', '\n');
            if (lineBreak >= 0) next = next[..lineBreak];
            if (!next.IsEmpty)
            {
                if (next.Length <= 88) return next.ToString();
                return string.Concat(next[..(char.IsHighSurrogate(next[87]) ? 87 : 88)], "…");
            }
        }
        return $"纯文本  ·  {text.Length:N0} 个字符";
    }

    public ShelfItem Item { get; }
    public string Title { get; }
    public string ListTitle { get; private set; } = "";
    public bool ShowDimensions => Item.IsCached && !Unavailable;
    public string Detail { get; private set; }
    public string DetailTip => IsExternal ? Item.Path! : Detail;
    public string ListDetail
    {
        get
        {
            if (!IsExternal) return Detail;
            if (IsFolder) return $"文件夹  ·  {Detail}";
            var extension = Path.GetExtension(Item.Path!);
            return extension.Length is > 1 and <= 7
                ? $"{extension[1..].ToUpperInvariant()}  ·  {Detail}" : Detail;
        }
    }
    public string GroupLabel { get; }
    public bool IsGrouped => GroupLabel.Length > 0;
    public bool IsImage => Item.Kind is ShelfKind.Image;
    public bool IsText => Item.Kind is ShelfKind.Text;
    public bool IsFolder => Item.Kind is ShelfKind.Folder;
    public bool IsExternal => !Item.IsCached && !IsText;
    public bool CanSave => IsText || IsImage;
    public string? ThumbnailPath => IsImage ? Item.Path : null;
    public LucideIconKind Icon => Item.Kind switch
    {
        ShelfKind.Image => LucideIconKind.Image,
        ShelfKind.Folder => LucideIconKind.Folder,
        ShelfKind.Text => LucideIconKind.FileText,
        _ => LucideIconKind.File
    };

    private static string CompactFolder(string directory)
    {
        if (directory.Length <= 18) return directory;
        var parent = Path.GetFileName(directory);
        var root = Path.GetPathRoot(directory)!;
        if (parent.Length == 0) return Abbreviate(directory);
        return (root.Length <= 4 ? root : "") + "…\\" + Abbreviate(parent);
    }

    private static string Abbreviate(string name)
    {
        if (name.Length <= 13) return name;
        var starts = StringInfo.ParseCombiningCharacters(name);
        return starts.Length <= 13 ? name : $"{name[..starts[6]]}…{name[starts[^6]..]}";
    }

    // Compare same-name sources from the parent outwards. Display the nearest
    // distinguishing folder first, and keep the full path in the tooltip.
    internal static void DistinguishSources(IReadOnlyList<ShelfRow> rows, IReadOnlyDictionary<Guid, long> captureOrder)
    {
        // Keep same-second captures distinct without displaying internal identifiers in the list.
        foreach (var captures in rows.Where(r => r.Item.IsCached).GroupBy(r => r.ListTitle))
        {
            if (captures.Count() < 2) continue;
            int index = 0;
            foreach (var row in captures.OrderBy(r => captureOrder[r.Item.Id]))
                row.ListTitle = $"{captures.Key}  ({++index})";
        }

        var comparer = StringComparer.OrdinalIgnoreCase;
        foreach (var files in rows.Where(r => r.IsExternal).GroupBy(r => r.Title, comparer))
        {
            if (files.Count() < 2) continue;
            var folders = files.ToDictionary(row => row, row =>
                Path.GetDirectoryName(row.Item.Path!)?.Split('\\', StringSplitOptions.RemoveEmptyEntries) ?? []);
            var remaining = files.ToArray();
            var depth = 1;
            while (remaining.Length > 0)
            {
                foreach (var row in remaining)
                {
                    var parts = folders[row];
                    if (parts.Length < depth) continue;
                    var source = Abbreviate(parts[^depth]);
                    row.Detail = depth == 1 ? source : $"{source} › {Abbreviate(parts[^1])}";
                }
                remaining = remaining.GroupBy(r => r.Detail, comparer).Where(g => g.Count() > 1).SelectMany(g => g).ToArray();
                if (!remaining.Any(row => folders[row].Length > depth)) break;
                depth++;
            }

            // Even two abbreviated directory names may coincide.
            int n = 1;
            foreach (var row in remaining.OrderBy(row => row.Item.Path, comparer))
                row.Detail = $"{n++} · {row.Detail}";
        }
    }

    [ObservableProperty] private bool _selected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowDimensions))] private bool _unavailable;
    [ObservableProperty] private bool _moveTarget;
}

public sealed partial class ShelfCategory(ShelfFilter filter, string name) : ObservableObject
{
    public ShelfFilter Filter { get; } = filter;
    public string Name { get; } = name;
    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _active;
}
