using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Tests.Panel;

public sealed class ShelfPanelTests
{
    private sealed class Fixture : IDisposable
    {
        public readonly Window Window;
        public readonly ShelfPanel View;
        public readonly ShelfPanelViewModel Model;
        public readonly ShelfSession Session = new();

        public Fixture(int width = 430, int height = 520)
        {
            Model = new ShelfPanelViewModel(Session, new ShelfTransfer(Path.GetTempPath()));
            View = new ShelfPanel { DataContext = Model };
            Window = new Window { Width = width, Height = height, Content = View };
            Window.Show();
            View.FocusList();
            Window.UpdateLayout();
        }

        public void AddItems()
        {
            Session.Current.Add([
                ShelfItem.FromPath(@"C:\Studio\12 月活动\冬日画报.pdf"),
                ShelfItem.FromText("将手机屏幕展示的付款页面，从正面拍摄，提交至活动页面。"),
                ShelfItem.FromPath(@"C:\Studio\12 月活动\图片素材", isDirectory: true),
                ShelfItem.FromImage(@"C:\Studio\12 月活动\页面截图.png", false),
                ShelfItem.FromText("第二段文字，保留  缩进")
            ]);
            Window.UpdateLayout();
        }

        public void KeyStroke(Key key, RawInputModifiers mods = RawInputModifiers.None)
        {
            Window.KeyPress(key, mods, PhysicalKey.None, null);
            Window.KeyRelease(key, mods, PhysicalKey.None, null);
            Window.UpdateLayout();
        }

        public void Click(Control c)
        {
            var pos = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(pos, MouseButton.Left);
            Window.MouseUp(pos, MouseButton.Left);
            Window.UpdateLayout();
        }

        public void Dispose()
        {
            Window.Close();
            Model.Dispose();
        }
    }

    [AvaloniaFact]
    public void KeyboardNavigatesPreviewsThenClosesOneLevelAtATime()
    {
        using var app = new Fixture();
        app.AddItems();
        bool dismissed = false;
        app.View.DismissRequested += () => dismissed = true;
        app.KeyStroke(Key.Down);
        app.KeyStroke(Key.Down);
        Assert.Equal(app.Session.Current.Items[1].Id, app.Model.Single?.Item.Id);
        app.KeyStroke(Key.Space);
        var pane = app.View.FindControl<Grid>("PreviewPane")!;
        Assert.True(pane.IsVisible);
        app.KeyStroke(Key.Escape);
        Assert.False(pane.IsVisible);
        Assert.True(app.Model.HasSelection);
        app.KeyStroke(Key.Escape);
        Assert.False(app.Model.HasSelection);
        Assert.False(dismissed);
        app.KeyStroke(Key.Escape);
        Assert.True(dismissed);
    }

    [AvaloniaFact]
    public void LongStatusTextDoesNotShiftTheListOrMixedActions()
    {
        using var app = new Fixture(380, 340);
        app.AddItems();
        app.KeyStroke(Key.A, RawInputModifiers.Control);
        var copy = app.View.FindControl<Button>("PrimaryButton")!;
        var drag = app.View.FindControl<Button>("DragButton")!;
        var cards = app.View.FindControl<ItemsControl>("Cards")!;
        Assert.Equal(5, app.Model.SelectedCount);
        Assert.True(copy.Bounds.Width > 80);
        Assert.True(drag.Bounds.Width > 80);
        var layout = (copy.Bounds, drag.Bounds, cards.Bounds);
        app.Model.Notify(new string('长', 300));
        app.Window.UpdateLayout();
        Assert.Equal(layout, (copy.Bounds, drag.Bounds, cards.Bounds));
        app.Model.Notify("");
        app.Window.UpdateLayout();
        Assert.Equal(layout, (copy.Bounds, drag.Bounds, cards.Bounds));
    }

    [AvaloniaFact]
    public void TabsAndRowsAcceptPointerSelectionAtMinimumWidth()
    {
        using var app = new Fixture(380, 340);
        app.AddItems();
        var textTab = app.View.GetVisualDescendants().OfType<Button>()
            .Single(b => b.DataContext is ShelfCategory { Filter: ShelfFilter.Text });
        app.Click(textTab);
        Assert.Equal(2, app.Model.Rows.Count);
        var title = app.View.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Text == app.Model.Rows[0].Title);
        app.Click(title);
        Assert.Equal(app.Model.Rows[0], app.Model.Single);
    }

    [AvaloniaFact]
    public void BoardPickerDoesNotSwitchBackToTheFirstAfterNewOrRename()
    {
        using var app = new Fixture();
        app.AddItems();
        app.Model.SetBoardName("资料", true);
        app.Model.SetBoardName("交付资料", false);
        app.Window.UpdateLayout();
        Assert.Equal("交付资料", app.Model.SelectedBoard?.Name);
        Assert.Equal(app.Model.Board.Name, app.View.FindControl<TextBlock>("BoardName")?.Text);
        Assert.True(app.Model.IsEmpty);
    }

    [AvaloniaFact]
    public void TextDropCopiesWithoutConsumingTheSource()
    {
        using var app = new Fixture();
        using var data = new DataTransfer();
        data.Add(DataTransferItem.CreateText("来自浏览器的文字"));
        var point = new Point(100, 200);
        app.Window.DragDrop(point, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
        app.Window.DragDrop(point, RawDragEventType.DragOver, data, DragDropEffects.Copy, RawInputModifiers.None);
        app.Window.DragDrop(point, RawDragEventType.Drop, data, DragDropEffects.Copy, RawInputModifiers.None);
        Assert.Equal("来自浏览器的文字", app.Model.Single?.Item.Text);
    }

    [AvaloniaFact]
    public async Task ClipboardCollectionAndCombinedCopyUseHeadlessClipboard()
    {
        using var app = new Fixture();
        var clipboard = app.Window.Clipboard!;
        await clipboard.SetTextAsync("这里有两行\r\n  文字");
        await app.View.CollectClipboardAsync();
        await clipboard.SetTextAsync("第二次复制");
        await app.View.CollectClipboardAsync();
        app.KeyStroke(Key.A, RawInputModifiers.Control);
        app.KeyStroke(Key.C, RawInputModifiers.Control);
        Assert.Equal($"这里有两行\r\n  文字{Environment.NewLine}第二次复制", await clipboard.TryGetTextAsync());
        Assert.Equal(2, app.Model.SelectedCount);
    }

    [AvaloniaFact]
    public void ThumbnailClickTogglesAndMixedDragDoesNotDiscardAnySelection()
    {
        using var app = new Fixture();
        app.AddItems();
        var image = app.Model.Rows[3];
        var thumbnail = app.View.GetVisualDescendants().OfType<Button>()
            .Single(c => c.Name == "Thumbnail" && c.DataContext == image);
        app.Model.Select(app.Model.Rows[1]);
        app.Click(thumbnail);
        Assert.Equal(2, app.Model.SelectedCount);
        var from = thumbnail.TranslatePoint(new Point(12, 12), app.Window)!.Value;
        app.Window.MouseDown(from, MouseButton.Left);
        app.Window.MouseMove(from + new Vector(50, 0), RawInputModifiers.LeftMouseButton);
        app.Window.MouseUp(from + new Vector(50, 0), MouseButton.Left);
        Assert.Contains("混合选择", app.Model.Status);
        Assert.Equal(2, app.Model.SelectedCount);
        app.Click(thumbnail);
        Assert.True(app.Model.Single?.IsText);
    }

    [AvaloniaFact]
    public void ReorderHandleMovesExactlyOneEntry()
    {
        using var app = new Fixture();
        app.AddItems();
        var grips = app.View.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Name == "Grip").ToArray();
        var first = app.Model.Rows[0].Item;
        var start = grips[0].TranslatePoint(new Point(10, 25), app.Window)!.Value;
        var end = grips[2].TranslatePoint(new Point(10, 25), app.Window)!.Value;
        app.Window.MouseDown(start, MouseButton.Left);
        app.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        app.Window.MouseUp(end, MouseButton.Left);
        Assert.Equal(first.Id, app.Model.Rows[2].Item.Id);
    }

    [AvaloniaFact]
    public void EditingTextDoesNotDeleteTheCardOnDelete()
    {
        using var app = new Fixture();
        app.AddItems();
        app.Model.Select(app.Model.Rows[1]);
        app.KeyStroke(Key.F2);
        var editor = app.View.FindControl<TextBox>("Editor")!;
        Assert.False(editor.IsReadOnly);
        app.KeyStroke(Key.Delete);
        Assert.Equal(5, app.Model.Rows.Count);
        editor.Text = "修改后的内容";
        app.Click(app.View.FindControl<Button>("CommitButton")!);
        Assert.Equal("修改后的内容", app.Model.Rows[1].Item.Text);
    }

    [AvaloniaFact]
    public void LongListVirtualizesRowsAndBringsKeyboardSelectionIntoView()
    {
        using var app = new Fixture();
        app.Session.Current.Add(Enumerable.Range(0, 500).Select(i => ShelfItem.FromText($"内容 {i}")));
        app.Window.UpdateLayout();
        var cards = app.View.FindControl<ItemsControl>("Cards")!;
        Assert.InRange(cards.GetRealizedContainers().Count(), 1, 24);
        app.KeyStroke(Key.Up);
        app.Window.UpdateLayout();
        Assert.EndsWith("499", app.Model.Single?.Title);
        Assert.NotNull(cards.ContainerFromIndex(499));
    }

    [AvaloniaFact]
    public void RowFlyoutReceivesItsOwnRowAndCanLaunchFloatingCard()
    {
        using var app = new Fixture();
        app.AddItems();
        var row = app.Model.Rows[1];
        var more = app.View.GetVisualDescendants().OfType<Button>()
            .Single(c => c.DataContext == row && c.Flyout is MenuFlyout);
        app.Click(more);
        var menu = Assert.IsType<MenuFlyout>(more.Flyout);
        Assert.True(menu.IsOpen);
        var floatEntry = menu.Items.OfType<MenuItem>().First();
        Assert.Same(row, floatEntry.DataContext);
        ShelfItem? floated = null;
        app.View.FloatRequested += item => floated = item;
        floatEntry.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(row.Item, floated);
    }

    [AvaloniaFact]
    public async Task ImagePreviewKeepsDimensionsAndDropsFileHandleAfterLoad()
    {
        using var app = new Fixture();
        var path = Path.Combine(AppContext.BaseDirectory, $"{Guid.NewGuid():N}.png");
        try
        {
            using (var frame = app.Window.CaptureRenderedFrame())
                frame!.Save(path, PngBitmapEncoderOptions.Default);
            app.Session.Current.Add([ShelfItem.FromImage(path, false)]);
            app.Model.SelectAll();
            app.KeyStroke(Key.Space);
            var image = app.View.FindControl<ShelfImage>("FullImage")!;
            for (var i = 0; i < 100 && image.Dimensions.Length == 0; i++)
                await Task.Delay(20, TestContext.Current.CancellationToken);
            Assert.False(image.Failed);
            Assert.Equal("430 × 520", image.Dimensions);
            using var handle = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Delete);
            app.KeyStroke(Key.Escape);
            Assert.Null(image.Source);
        }
        finally { File.Delete(path); }
    }

}
