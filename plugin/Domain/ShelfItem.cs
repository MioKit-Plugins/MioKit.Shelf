using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using FilePath = System.IO.Path;

namespace MioKit.Shelf.Domain;

public enum ShelfKind { File, Folder, Text, Image }

public enum ShelfFilter { All, Files, Text, Images }

/// <summary>A reference or a text snapshot. Never reads, moves or deletes a file.</summary>
public sealed record ShelfItem
{
    public Guid Id { get; }
    public ShelfKind Kind { get; }
    public string? Path { get; }
    public string? Text { get; private init; }
    public bool IsCached { get; }
    public Guid? GroupId { get; private init; }

    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (Path is not null)
                return FilePath.GetFileName(Path) is { Length: > 0 } name ? name : Path;

            var text = Text!.AsSpan().TrimStart();
            int end = text.IndexOfAny('\r', '\n');
            if (end >= 0)
                text = text[..end];
            if (text.IsEmpty)
                return "空白文本";
            if (text.Length <= 80)
                return text.ToString();
            int limit = char.IsHighSurrogate(text[79]) ? 79 : 80;
            return string.Concat(text[..limit], "…");
        }
    }

    // The public constructor also validates items rehydrated from a saved session.
    public ShelfItem(Guid id, ShelfKind kind, string? path, string? text,
        bool isCached = false, Guid? groupId = null)
    {
        if (id == Guid.Empty || groupId == Guid.Empty)
            throw new ArgumentException("条目和分组标识不能为空。");
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (isCached && kind != ShelfKind.Image)
            throw new ArgumentException("只有无源图片可以标记为图片缓存。", nameof(isCached));

        if (kind == ShelfKind.Text)
        {
            ArgumentException.ThrowIfNullOrEmpty(text);
            if (path is not null)
                throw new ArgumentException("文本条目不能引用文件。", nameof(path));
        }
        else
        {
            if (text is not null)
                throw new ArgumentException("文件条目不能附带正文。", nameof(text));
            if (string.IsNullOrWhiteSpace(path) || !FilePath.IsPathFullyQualified(path))
                throw new ArgumentException("暂存文件需要完整路径。", nameof(path));
            Path = FilePath.TrimEndingDirectorySeparator(FilePath.GetFullPath(path));
        }

        Id = id;
        Kind = kind;
        Text = text;
        IsCached = isCached;
        GroupId = groupId;
    }

    public static ShelfItem FromText(string text) => new(Guid.NewGuid(), ShelfKind.Text, null, text);

    public static ShelfItem FromPath(string path, bool isDirectory = false, bool isImage = false)
    {
        var kind = isDirectory ? ShelfKind.Folder : isImage ? ShelfKind.Image : ShelfKind.File;
        return new ShelfItem(Guid.NewGuid(), kind, path, null);
    }

    public static ShelfItem FromImage(string path, bool isCached = true) =>
        new(Guid.NewGuid(), ShelfKind.Image, path, null, isCached);

    internal ShelfItem WithGroup(Guid? group) => this with { GroupId = group };

    internal ShelfItem WithText(string text) => this with { Text = text };
}

public sealed record ShelfAddResult(IReadOnlyList<ShelfItem> Added, IReadOnlyList<ShelfItem> Duplicates);

/// <summary>Frozen in board order, independent of click order and subsequent edits.</summary>
public sealed class ShelfPlan
{
    public IReadOnlyList<ShelfItem> Items { get; }
    public IReadOnlyList<ShelfItem> Texts { get; }
    public IReadOnlyList<ShelfItem> Attachments { get; }
    public bool IsMixed => Texts.Count > 0 && Attachments.Count > 0;
    public string MergedText => string.Join(Environment.NewLine, Texts.Select(item => item.Text));

    public ShelfPlan(IEnumerable<ShelfItem> items)
    {
        Items = Array.AsReadOnly(items.ToArray());
        Texts = Array.AsReadOnly(Items.Where(item => item.Kind == ShelfKind.Text).ToArray());
        Attachments = Array.AsReadOnly(Items.Where(item => item.Kind != ShelfKind.Text).ToArray());
    }
}
