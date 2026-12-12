using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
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
        Assert.Equal("拖出 3 个附件", app.Model.DragLabel);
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
    public void ThreeDigitMixedActionsFitAtMinimumWidth()
    {
        using var app = new Fixture(380, 340);
        app.Session.Current.Add(Enumerable.Range(1, 888).Select(i => ShelfItem.FromPath($@"C:\Mocks\{i}.txt"))
            .Concat(Enumerable.Range(1, 888).Select(i => ShelfItem.FromText($"备注 {i}"))));
        app.Window.UpdateLayout();
        app.KeyStroke(Key.A, RawInputModifiers.Control);
        Assert.Equal("合并复制 888 段", app.Model.CopyLabel);
        Assert.Equal("拖出附件 888", app.Model.DragLabel);
        foreach (var name in new[] { "DragButton", "PrimaryButton" })
        {
            var button = app.View.FindControl<Button>(name)!;
            var label = button.GetVisualDescendants().OfType<TextBlock>().Single();
            var start = label.TranslatePoint(new Point(0, 0), button)!.Value;
            var end = label.TranslatePoint(new Point(label.Bounds.Width, label.Bounds.Height), button)!.Value;
            Assert.InRange(start.X, 0, button.Bounds.Width);
            Assert.InRange(end.X, start.X + 60, button.Bounds.Width);
            Assert.InRange(end.Y - start.Y, 11, button.Bounds.Height);
        }
    }

    [AvaloniaFact]
    public void ActiveTabNameAndCountContrastWithTheIndicatorInBothThemes()
    {
        using var app = new Fixture(380, 340);
        app.AddItems();
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            app.Window.RequestedThemeVariant = theme;
            foreach (var category in app.Model.Categories)
            {
                app.Model.ShowFilter(category.Filter);
                app.Window.UpdateLayout();
                var button = app.View.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.DataContext == category);
                var indicator = ((Grid)button.Parent!).Children.OfType<Border>().Single();
                var labels = ((StackPanel)button.Content!).Children.OfType<TextBlock>().ToArray();
                Assert.True(indicator.IsVisible);
                Assert.Equal(category.Name, labels[0].Text);
                Assert.Equal(category.Count.ToString(), labels[1].Text);
                var background = Assert.IsAssignableFrom<ISolidColorBrush>(indicator.Background);
                foreach (var text in labels)
                {
                    Assert.True(text.IsEffectivelyVisible && text.Bounds.Width > 0);
                    var foreground = Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground);
                    Assert.NotEqual(background.Color, foreground.Color);
                    Assert.Equal(byte.MaxValue, foreground.Color.A);
                }
            }
        }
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
    public void BoardTitleKeepsTheChevronAndToolbarInViewAtMinimumWidth()
    {
        using var app = new Fixture(380, 340);
        var name = app.View.FindControl<TextBlock>("BoardName")!;
        var arrow = app.View.FindControl<Control>("BoardArrow")!;
        var add = app.View.FindControl<Button>("AddBoard")!;
        var picker = app.View.FindControl<Button>("BoardPicker")!;
        var addPosition = add.TranslatePoint(default, app.Window);
        var title = new string('测', 40);
        app.Model.SetBoardName(title, true);
        app.Window.UpdateLayout();
        Assert.Equal(title, name.Text);
        Assert.Equal(title, ToolTip.GetTip(picker));
        var arrowX = arrow.TranslatePoint(default, app.Window)!.Value.X;
        Assert.True(arrow.IsEffectivelyVisible && arrow.Bounds.Width >= 12);
        Assert.True(arrowX >= name.TranslatePoint(default, app.Window)!.Value.X + name.Bounds.Width);
        Assert.True(arrowX + arrow.Bounds.Width <= addPosition!.Value.X);
        Assert.Equal(addPosition, add.TranslatePoint(default, app.Window));
        app.Click(picker);
        Assert.True(app.View.IsInteracting);
    }

    [AvaloniaFact]
    public async Task QuickActionsAppearWithoutMovingTheCardAndRespectKeyboardFocus()
    {
        using var app = new Fixture();
        app.AddItems();
        var row = app.Model.Rows[0];
        var children = app.View.GetVisualDescendants().OfType<Control>().Where(c => c.DataContext == row).ToList();
        var title = children.Single(c => c.Name == "RowTitle");
        var copy = children.OfType<Button>().Single(c => c.Name == "QuickCopy");
        var preview = children.OfType<Button>().Single(c => c.Name == "QuickPreview");
        var location = title.TranslatePoint(default, app.Window)!.Value;
        var geometry = (title.Bounds, copy.Bounds, preview.Bounds);
        Assert.Equal(0, preview.Opacity);
        app.Window.MouseMove(location + new Point(4, 4));
        app.Window.UpdateLayout();
        await Task.Delay(180, TestContext.Current.CancellationToken);
        Assert.Equal(1, preview.Opacity);
        Assert.Equal(1, copy.Opacity);
        Assert.Equal(geometry, (title.Bounds, copy.Bounds, preview.Bounds));
        Assert.True(preview.Focus());
        app.Window.MouseMove(new Point(1, 1));
        app.Window.UpdateLayout();
        await Task.Delay(180, TestContext.Current.CancellationToken);
        Assert.Equal(1, preview.Opacity);
        Assert.Equal(location, title.TranslatePoint(default, app.Window));
        Assert.Equal(geometry, (title.Bounds, copy.Bounds, preview.Bounds));
        app.Click(preview);
        Assert.True(app.View.FindControl<Grid>("PreviewPane")!.IsVisible);
    }

    [AvaloniaFact]
    public void LongFeedbackCannotObscureUndoWhenTheBoardIsEmpty()
    {
        using var app = new Fixture(380, 340);
        app.AddItems();
        app.Model.Board.Clear();
        app.Window.UpdateLayout();
        var undo = app.View.FindControl<Button>("UndoButton")!;
        var status = app.View.FindControl<TextBlock>("StatusText")!;
        var origin = undo.TranslatePoint(default, app.Window)!.Value;
        Assert.True(undo.IsEffectivelyVisible);
        app.Model.Notify(new string('测', 300));
        app.Window.UpdateLayout();
        Assert.Equal(origin, undo.TranslatePoint(default, app.Window));
        Assert.True(status.TranslatePoint(default, app.Window)!.Value.X + status.Bounds.Width <= origin.X);
        app.Click(undo);
        Assert.Equal(5, app.Model.Rows.Count);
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
    public async Task MultiFileDropIsGroupedAndCanBeSplitAgain()
    {
        using var app = new Fixture();
        var dir = Directory.CreateTempSubdirectory("ShelfPanel-");
        try
        {
            var paths = new[] { Path.Combine(dir.FullName, "a.txt"), Path.Combine(dir.FullName, "b.txt") };
            foreach (var path in paths)
                await File.WriteAllTextAsync(path, "demo", TestContext.Current.CancellationToken);
            using var payload = await app.Model.Transfer.PrepareAsync(app.Window.StorageProvider,
                paths.Select(path => ShelfItem.FromPath(path)).ToArray(), TransferMode.Attachments,
                TestContext.Current.CancellationToken);
            foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
                app.Window.DragDrop(new Point(100, 200), step, payload, DragDropEffects.Copy, RawInputModifiers.None);
            await app.Model.PendingTransfer;
            Assert.Equal(2, app.Model.SelectedCount);
            Assert.True(app.Model.CanUngroup);
            app.Model.UngroupCommand.Execute(null);
            Assert.All(app.Model.Rows, row => Assert.False(row.IsGrouped));
            Assert.Equal(paths, app.Model.Rows.Select(r => r.Item.Path));
        }
        finally { dir.Delete(true); }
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
    public void UnsupportedDropGivesAnAlternativeWithoutCreatingAnItem()
    {
        using var app = new Fixture();
        using var empty = new DataTransfer();
        var point = new Point(100, 200);
        foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver })
            app.Window.DragDrop(point, step, empty, DragDropEffects.Copy, RawInputModifiers.None);
        Assert.True(app.View.FindControl<Border>("DropLayer")!.IsVisible);
        Assert.Contains("另存", app.View.FindControl<TextBlock>("DropMessage")!.Text);
        app.Window.DragDrop(point, RawDragEventType.DragLeave, empty, DragDropEffects.None, RawInputModifiers.None);
        Assert.False(app.View.FindControl<Border>("DropLayer")!.IsVisible);
        Assert.Empty(app.Model.Rows);
    }

    [AvaloniaFact]
    public void CancellingReorderOrLeavingDropTargetPreservesSelectionAndOrder()
    {
        using var app = new Fixture();
        app.AddItems();
        app.Model.SelectAll();
        var ids = app.Model.Plan().Items.Select(i => i.Id).ToArray();
        var grips = app.View.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "Grip").ToArray();
        var start = grips[0].TranslatePoint(new Point(10, 25), app.Window)!.Value;
        var end = grips[2].TranslatePoint(new Point(10, 25), app.Window)!.Value;
        app.Window.MouseDown(start, MouseButton.Left);
        app.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        app.KeyStroke(Key.Escape);
        app.Window.MouseUp(end, MouseButton.Left);
        Assert.DoesNotContain(app.Model.Rows, row => row.MoveTarget);
        Assert.Equal(ids, app.Model.Plan().Items.Select(i => i.Id));
        using var data = new DataTransfer();
        data.Add(DataTransferItem.CreateText("取消这次放入"));
        foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.DragLeave })
            app.Window.DragDrop(end, step, data, DragDropEffects.Copy, RawInputModifiers.None);
        Assert.False(app.View.FindControl<Border>("DropLayer")!.IsVisible);
        Assert.Equal(ids, app.Session.Current.Items.Select(i => i.Id));
        Assert.Equal(ids, app.Model.Plan().Items.Select(i => i.Id));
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

    [AvaloniaFact]
    public async Task MixedClipboardShortcutOffersBothFormatsAndKeepsSelection()
    {
        using var app = new Fixture();
        app.AddItems();
        var clipboard = app.Window.Clipboard!;
        await clipboard.SetTextAsync("之前的内容");
        app.KeyStroke(Key.A, RawInputModifiers.Control);
        app.KeyStroke(Key.C, RawInputModifiers.Control);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
        Assert.True(app.View.IsInteracting);
        Assert.Equal("之前的内容", await clipboard.TryGetTextAsync());
        var focus = Assert.IsAssignableFrom<Control>(app.Window.FocusManager!.GetFocusedElement());
        var popup = TopLevel.GetTopLevel(focus)!;
        var commands = popup.GetVisualDescendants().OfType<MenuItem>().ToArray();
        Assert.Contains(commands, c => c.Header as string == "复制 3 个附件");
        var text = Assert.Single(commands, c => c.Header as string == "复制 2 段文字");
        Assert.True(text.Focus());
        popup.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        popup.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        await app.Model.PendingTransfer;
        Assert.Equal(app.Model.Plan().MergedText, await clipboard.TryGetTextAsync());
        Assert.Equal(5, app.Model.SelectedCount);
    }

    [AvaloniaFact]
    public void RightClickMenuRefersToThatRowWithoutChangingSelection()
    {
        using var app = new Fixture();
        app.AddItems();
        app.Model.Select(app.Model.Rows[1]);
        var row = app.Model.Rows[2];
        var button = app.View.GetVisualDescendants().OfType<Button>()
            .Single(b => b.DataContext == row && b.Flyout is MenuFlyout);
        var title = app.View.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == row.Title);
        var point = title.TranslatePoint(new Point(5, 5), app.Window)!.Value;
        app.Window.MouseDown(point, MouseButton.Right);
        app.Window.MouseUp(point, MouseButton.Right);
        app.Window.UpdateLayout();
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        Assert.True(menu.IsOpen);
        Assert.Same(row, menu.Items.OfType<MenuItem>().First().DataContext);
        Assert.Same(app.Model.Rows[1], app.Model.Single);
    }

    [AvaloniaFact]
    public async Task EditorOwnsClipboardShortcutsAndEscapeDiscardsOnlyItsChanges()
    {
        using var app = new Fixture();
        app.AddItems();
        var note = app.Model.Rows[1];
        app.Model.Select(note);
        app.KeyStroke(Key.F2);
        var editor = app.View.FindControl<TextBox>("Editor")!;
        var clipboard = app.Window.Clipboard!;
        app.KeyStroke(Key.A, RawInputModifiers.Control);
        app.KeyStroke(Key.C, RawInputModifiers.Control);
        Assert.Equal(note.Item.Text, await clipboard.TryGetTextAsync());
        await clipboard.SetTextAsync("未保存的编辑");
        app.KeyStroke(Key.V, RawInputModifiers.Control);
        Assert.Equal("未保存的编辑", editor.Text);
        app.KeyStroke(Key.Escape);
        Assert.False(app.View.FindControl<Grid>("PreviewPane")!.IsVisible);
        Assert.Equal(note.Item.Text, app.Model.Single?.Item.Text);
        Assert.Equal(5, app.Model.Rows.Count);
    }

}
