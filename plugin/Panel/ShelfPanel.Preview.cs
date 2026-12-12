using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Panel;

public partial class ShelfPanel
{
    private enum BoardAction { Create, Rename, Close }
    private BoardAction _boardAction;
    private ShelfRow? _preview;
    private double _zoom;

    private void ShowPreview(ShelfRow row, bool edit)
    {
        _preview = row;
        PreviewTitle.Text = row.ListTitle;
        ToolTip.SetTip(PreviewTitle, row.Title);
        PreviewStatus.Text = row.Detail;
        PreviewStatus.IsVisible = !row.IsImage;
        ToolTip.SetTip(PreviewStatus, row.DetailTip);
        ImageStatus.IsVisible = row.IsImage;
        Editor.IsVisible = !row.IsImage;
        Editor.IsUndoEnabled = false;
        Editor.Text = row.Item.Text ?? row.Item.Path;
        Editor.IsUndoEnabled = true;
        Editor.CaretIndex = 0;
        Editor.IsReadOnly = true;
        ImageView.IsVisible = row.IsImage;
        FullImage.SourcePath = row.ThumbnailPath;
        ZoomButton.IsVisible = row.IsImage;
        SaveButton.IsVisible = row.CanSave;
        EditButton.IsVisible = row.IsText;
        CommitButton.IsVisible = false;
        PreviewCopyButton.IsVisible = true;
        PreviewCopyButton.Content = row.IsImage ? "复制图片" : row.IsText ? "复制文字" : "复制附件";
        PreviewPane.IsVisible = true;
        Main.IsVisible = false;
        SetZoom(0);
        ImageView.SizeChanged += PreviewResized;
        Focus();
        if (edit) EnableEditing();
    }

    private void PreviewResized(object? sender, SizeChangedEventArgs e)
    {
        if (_zoom == 0) SetZoom(0);
    }

    private void SetZoom(double value)
    {
        _zoom = value;
        FullImage.Width = value == 0 ? Math.Max(1, ImageView.Bounds.Width - 2) : FullImage.PixelWidth * value;
        FullImage.Height = value == 0 ? Math.Max(1, ImageView.Bounds.Height - 2) : FullImage.PixelHeight * value;
        ZoomButton.Content = value == 0 ? "原始尺寸" : "适应窗口";
    }

    private void ToggleZoom(object? sender, RoutedEventArgs e)
    {
        if (FullImage.PixelWidth > 0) SetZoom(_zoom == 0 ? 1 : 0);
    }

    private void ZoomImage(object? sender, PointerWheelEventArgs e)
    {
        if (FullImage.PixelWidth == 0) return;
        var start = _zoom == 0
            ? Math.Min(FullImage.Width / FullImage.PixelWidth, FullImage.Height / FullImage.PixelHeight)
            : _zoom;
        SetZoom(Math.Clamp(start * Math.Pow(1.16, e.Delta.Y), 0.01, 8));
        e.Handled = true;
    }

    private void EnableEditing()
    {
        Editor.IsReadOnly = false;
        EditButton.IsVisible = SaveButton.IsVisible = PreviewCopyButton.IsVisible = false;
        CommitButton.IsVisible = true;
        PreviewStatus.Text = "正在编辑暂存副本，按 Esc 放弃修改";
        Editor.Focus();
    }

    private void CommitEdit(object? sender, RoutedEventArgs e)
    {
        if (_preview == null || Model == null) return;
        if (string.IsNullOrEmpty(Editor.Text))
        {
            PreviewStatus.Text = "请输入文字后再保存";
            Editor.Focus();
            return;
        }
        if (Model.Edit(_preview, Editor.Text)) Model.Notify("已保存修改");
        CloseOverlay(sender, e);
    }

    private void PreviewRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) ShowPreview(row, false);
    }

    private void EditRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { IsText: true } row) ShowPreview(row, true);
    }

    private void StartEdit(object? sender, RoutedEventArgs e) => EnableEditing();

    private async void CopyPreview(object? sender, RoutedEventArgs e)
    {
        if (_preview != null) await CopySingleAsync(_preview);
    }

    private void FloatPreview(object? sender, RoutedEventArgs e)
    {
        if (_preview != null) FloatRequested?.Invoke(_preview.Item);
    }

    private Task SaveAsAsync(ShelfRow row) => RunAsync(async (vm, owner, token) =>
    {
        var saved = await vm.Transfer.SaveAsAsync(owner, [row.Item],
            row.IsImage ? TransferMode.Image : TransferMode.TextFile, token);
        token.ThrowIfCancellationRequested();
        if (saved) Report(vm, "已另存为文件");
    });

    private async void SavePreview(object? sender, RoutedEventArgs e)
    {
        if (_preview != null) await SaveAsAsync(_preview);
    }

    private async void SaveRow(object? sender, RoutedEventArgs e)
    {
        if (RowFrom(sender) is { } row) await SaveAsAsync(row);
    }

    private void NewBoard(object? sender, RoutedEventArgs e) => ShowBoardForm(BoardAction.Create);
    private void RenameBoard(object? sender, RoutedEventArgs e) => ShowBoardForm(BoardAction.Rename);
    private void CloseBoard(object? sender, RoutedEventArgs e) => ShowBoardForm(BoardAction.Close);

    private void ShowBoardForm(BoardAction action)
    {
        _boardAction = action;
        BoardInput.IsVisible = action != BoardAction.Close;
        CloseHint.IsVisible = !BoardInput.IsVisible;
        BoardInput.Text = action == BoardAction.Rename ? Model?.Board.Name : "";
        BoardTitle.Text = action switch
        {
            BoardAction.Create => "新建中转站",
            BoardAction.Rename => "重命名中转站",
            _ => "关闭当前中转站？"
        };
        ConfirmBoard.Classes.Set("action", action != BoardAction.Close);
        ConfirmBoard.Classes.Set("Destructive", action == BoardAction.Close);
        ConfirmBoard.Content = action switch
        {
            BoardAction.Create => "新建",
            BoardAction.Rename => "保存",
            _ => "关闭此站"
        };
        BoardError.Text = "";
        BoardLayer.IsVisible = true;
        Main.IsEnabled = false;
        Dispatcher.UIThread.Post(() =>
        {
            if (!BoardLayer.IsVisible) return;
            if (BoardInput.IsVisible)
            {
                BoardInput.Focus();
                BoardInput.SelectAll();
            }
            else Focus();
        }, DispatcherPriority.Input);
    }

    private void BoardKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SubmitBoard(sender, e);
    }

    private void SubmitBoard(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } vm) return;
        if (_boardAction == BoardAction.Close) vm.CloseBoard();
        else
        {
            var name = BoardInput.Text?.Trim() ?? "";
            var create = _boardAction == BoardAction.Create;
            if (name.Length == 0)
            {
                BoardError.Text = "请输入中转站名称";
                return;
            }
            if (vm.Boards.Any(b => (create || b != vm.Board) &&
                                  string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                BoardError.Text = "已有同名中转站，请换个名称";
                return;
            }
            vm.SetBoardName(name, create);
        }
        CloseOverlay(sender, e);
    }

    private void HideOverlay()
    {
        BoardLayer.IsVisible = false;
        PreviewPane.IsVisible = false;
        Main.IsEnabled = Main.IsVisible = true;
        _preview = null;
        ImageView.SizeChanged -= PreviewResized;
        FullImage.SourcePath = null;
        Editor.Text = null;
    }

    private void CloseOverlay(object? sender, RoutedEventArgs e)
    {
        HideOverlay();
        Focus();
    }
}
