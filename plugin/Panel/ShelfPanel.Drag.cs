using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Panel;

public partial class ShelfPanel
{
    private sealed record Gesture(PointerPressedEventArgs Press, Point Start, ShelfRow? Row, bool Sorting, bool Toggle);
    private Gesture? _gesture;
    private ShelfRow? _target;

    private bool Accepts(DragEventArgs e) =>
        !BoardLayer.IsVisible && !PreviewPane.IsVisible &&
        Model is { Busy: false } vm && e.DragEffects.HasFlag(DragDropEffects.Copy) &&
        vm.Transfer.CanDrop(e.DataTransfer);

    private void DragOver(object? sender, DragEventArgs e)
    {
        var accepted = Accepts(e);
        var unsupported = !accepted && !BoardLayer.IsVisible && !PreviewPane.IsVisible &&
                          Model is { Busy: false, Transfer.IsDragging: false };
        DropLayer.IsVisible = accepted || unsupported;
        DropMessage.Text = accepted ? "松开暂存" : e.DragEffects.HasFlag(DragDropEffects.Copy)
            ? "缺少文件或正文，请先另存或解压" : "来源不允许复制，请先另存文件";
        e.DragEffects = accepted ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void AcceptDrop(object? sender, DragEventArgs e)
    {
        DropLayer.IsVisible = false;
        e.Handled = true;
        e.DragEffects = Accepts(e) ? DragDropEffects.Copy : DragDropEffects.None;
        if (e.DragEffects == DragDropEffects.Copy) await CollectAsync(e.DataTransfer);
    }

    private void RowPress(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) != null) return;
        if (RowFrom(sender) is not { } row) return;
        if (e.ClickCount == 2 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            ShowPreview(row, false);
            return;
        }
        BeginGesture(e, row, false);
    }

    // A thumbnail is both a selection toggle and the natural drag origin for pictures.
    // Capture the press before Button handles it, then distinguish a click on release.
    private void ThumbnailPress(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true)
            is { Name: "Thumbnail", DataContext: ShelfRow row })
            BeginGesture(e, row, sorting: false, toggle: true);
    }

    private void HandlePress(object? sender, PointerPressedEventArgs e)
    {
        if (RowFrom(sender) is { } row) BeginGesture(e, row, true);
    }

    private void FooterPress(object? sender, PointerPressedEventArgs e) => BeginGesture(e, null, false);

    private void BeginGesture(PointerPressedEventArgs e, ShelfRow? row, bool sorting, bool toggle = false)
    {
        if (Model is not { Busy: false } || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        Focus();
        _gesture = new Gesture(e, e.GetPosition(this), row, sorting, toggle);
        e.Pointer.Capture(this);
    }

    private void EndGesture()
    {
        var pointer = _gesture?.Press.Pointer;
        _gesture = null;
        if (_target != null) _target.MoveTarget = false;
        _target = null;
        if (pointer?.Captured == this) pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_gesture?.Press.Pointer == e.Pointer) EndGesture();
    }

    protected override async void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_gesture is not { } gesture || gesture.Press.Pointer != e.Pointer || Model is not { } vm) return;
        var delta = e.GetPosition(this) - gesture.Start;
        if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
        if (gesture.Sorting)
        {
            var position = e.GetPosition(Scroller);
            if (position.Y < 16) Scroller.LineUp();
            if (position.Y > Scroller.Bounds.Height - 16) Scroller.LineDown();
            var target = (Scroller.InputHitTest(position) as StyledElement)?.DataContext as ShelfRow;
            if (_target != null) _target.MoveTarget = false;
            _target = target;
            if (target != null) target.MoveTarget = true;
            return;
        }
        EndGesture();
        // Defer click selection until release. Pressing one already selected item must not
        // collapse a multi-selection before the drag threshold has been crossed.
        var plan = gesture.Row is { Selected: false } single
            ? new ShelfPlan([single.Item])
            : vm.Plan();
        if (plan.Items.Count == 0) return;
        if (plan.IsMixed && gesture.Row != null)
        {
            vm.Notify("混合选择请用下方按钮分别取用");
            return;
        }
        var files = plan.Attachments.Count > 0;
        var payload = files ? plan.Attachments : plan.Texts;
        await RunAsync(async (model, owner, token) =>
        {
            var effect = await model.Transfer.DragAsync(owner, gesture.Press, payload,
                files ? TransferMode.Attachments : TransferMode.Text, token);
            token.ThrowIfCancellationRequested();
            model.Notify(effect == DragDropEffects.None ? "未放入目标，内容已保留" : "已拖出，内容仍可取用");
        });
    }

    protected override async void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_gesture is not { } gesture || gesture.Press.Pointer != e.Pointer || Model is not { } vm) return;
        var target = _target;
        EndGesture();
        e.Handled = true;
        if (!new Rect(Bounds.Size).Contains(e.GetPosition(this))) return;
        if (gesture.Row == null)
        {
            await CopyDragPayloadAsync();
            return;
        }
        if (gesture.Sorting)
        {
            if (target != null) vm.Move(gesture.Row, target);
            return;
        }
        vm.Select(gesture.Row, gesture.Toggle || e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
    }
}
