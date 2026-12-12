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
        Detail = item.Kind switch
        {
            ShelfKind.Text => $"{item.Text!.Length:N0} 个字符",
            ShelfKind.Image when item.IsCached => "剪贴板图片",
            _ => Path.GetDirectoryName(item.Path!) ?? item.Path!
        };
        GroupLabel = groupSize > 1 ? $"{groupSize} 项" : "";
    }

    public ShelfItem Item { get; }
    public string Title { get; }
    public string Detail { get; }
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

    [ObservableProperty] private bool _selected;
    [ObservableProperty] private bool _unavailable;
    [ObservableProperty] private bool _moveTarget;
}

public sealed partial class ShelfCategory(ShelfFilter filter, string name) : ObservableObject
{
    public ShelfFilter Filter { get; } = filter;
    public string Name { get; } = name;
    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _active;
}
