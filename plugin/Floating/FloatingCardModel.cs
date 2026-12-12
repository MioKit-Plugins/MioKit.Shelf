using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Floating;

public sealed partial class FloatingCardModel : ObservableObject
{
    public Guid BoardId { get; }
    public bool IsText => Item.Kind == ShelfKind.Text;
    public bool IsImage => Item.Kind == ShelfKind.Image;
    public string? ImagePath => IsImage ? Item.Path : null;
    public bool IsFileList => !IsText && !IsImage;
    public string CopyLabel => IsText ? "复制全文" : IsImage ? "复制图片" : "复制文件";
    public TransferMode CopyMode => IsText ? TransferMode.Text : IsImage ? TransferMode.Image : TransferMode.Attachments;
    public TransferMode DragMode => IsText ? TransferMode.Text : TransferMode.Attachments;

    [ObservableProperty] private ShelfItem _item;
    [ObservableProperty] private IReadOnlyList<ShelfItem> _items = [];
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private double _zoom = 1;

    internal FloatingCardModel(ShelfBoard board, ShelfItem item)
    {
        BoardId = board.Id;
        _item = item;
        Refresh(board);
    }

    internal bool Refresh(ShelfBoard board)
    {
        var active = board.Items.FirstOrDefault(i => i.Id == Item.Id);
        if (active is null)
            return false;

        Item = active;
        // File cards show all attachments in their group, never append text as a path.
        var items = IsFileList && active.GroupId is { } group
            ? board.Items.Where(i => i.GroupId == group && i.Kind != ShelfKind.Text).ToArray()
            : [active];
        if (!items.SequenceEqual(Items))
        {
            Items = items;
            Message = "";
        }
        Title = IsText ? $"文本 · {board.Name}" : IsImage ? $"图片 · {board.Name}" : $"文件 ({items.Length}) · {board.Name}";
        return true;
    }

    [RelayCommand] public void ZoomIn() => Zoom = Math.Min(8, Zoom * 1.25);
    [RelayCommand] public void ZoomOut() => Zoom = Math.Max(0.25, Zoom / 1.25);
    [RelayCommand] public void Fit() => Zoom = 1;
}
