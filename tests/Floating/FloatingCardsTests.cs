using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Avalonia.Xaml.Interactivity;
using MioKit.Sdk.Behaviors;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Floating;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Transfer;
using SkiaSharp;

namespace MioKit.Shelf.Tests.Floating;

public sealed class FloatingCardsTests
{
    private readonly ShelfSession _session = new();
    private readonly ShelfTransfer _transfer = new(Path.GetTempPath());

    [AvaloniaFact]
    public async Task TextCard_IsUniqueMirrorsEditsAndCopiesUpdatedText()
    {
        var cards = new FloatingCards(_session, _transfer);
        var text = ShelfItem.FromText("original");
        _session.Current.Add([text]);
        try
        {
            cards.Show(text, preview: true);
            cards.Show(text, preview: true);
            var card = Assert.Single(cards.OpenWindows);
            Assert.True(card.CanPin);
            Assert.True(card.Topmost);
            Assert.Empty(Interaction.GetBehaviors(card).OfType<PluginWindowBehavior>());
            Assert.True(_session.Current.Edit(text.Id, "updated\n  text"));
            var body = card.FindControl<SelectableTextBlock>("Body");
            Assert.NotNull(body);
            Assert.Equal("updated\n  text", body.Text);
            using var frame = card.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var copy = card.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "复制全文"));
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("updated\n  text", await card.Clipboard!.TryGetTextAsync());
            card.Close();
            Assert.Empty(cards.OpenWindows);
            Assert.Single(_session.Current.Items);
        }
        finally { cards.CloseAll(); }
    }

    [AvaloniaFact]
    public void HostedCard_AttachesPluginBehaviorAndCanReopenAfterClosing()
    {
        var cards = new FloatingCards(_session, _transfer);
        var item = ShelfItem.FromText("repeat");
        _session.Current.Add([item]);
        try
        {
            cards.Show(item, preview: false);
            var first = Assert.Single(cards.OpenWindows);
            var behavior = Assert.Single(Interaction.GetBehaviors(first).OfType<PluginWindowBehavior>());
            Assert.Equal(ShelfConst.PluginId, behavior.Type);
            first.Close();
            cards.Show(item, preview: false);
            Assert.NotSame(first, Assert.Single(cards.OpenWindows));
        }
        finally { cards.CloseAll(); }
    }

    [AvaloniaFact]
    public void FileCard_MirrorsGroupOrderFiltersTextAndSurvivesBoardSwitch()
    {
        var cards = new FloatingCards(_session, _transfer);
        var original = _session.Current;
        var item = ShelfItem.FromPath(@"D:\docs\one.pdf");
        var image = ShelfItem.FromImage(@"D:\docs\two.png", isCached: false);
        original.Add([item, ShelfItem.FromText("not a file"), image], group: true);
        try
        {
            cards.Show(item, preview: true);
            var card = Assert.Single(cards.OpenWindows);
            card.RequestedThemeVariant = ThemeVariant.Dark;
            using var frame = card.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var rowButtons = card.GetVisualDescendants().OfType<ListBoxItem>()
                .SelectMany(row => row.GetVisualDescendants().OfType<Button>()).ToArray();
            Assert.Equal(4, rowButtons.Length);
            Assert.All(rowButtons, button => Assert.Contains(button.GetVisualDescendants(),
                child => child is Lucide.Avalonia.LucideIcon && child.IsEffectivelyVisible && child.Bounds.Width > 0));
            Assert.Equal(TransferMode.Attachments, card.Model.DragMode);
            Assert.Equal(new[] { item.Id, image.Id }, card.Model.Items.Select(i => i.Id));
            original.Move(image.Id, 0);
            Assert.Equal(new[] { image.Id, item.Id }, card.Model.Items.Select(i => i.Id));
            _session.Create("other board");
            Assert.True(card.IsVisible);
            original.Remove([image.Id]);
            Assert.Equal(item.Id, Assert.Single(card.Model.Items).Id);
            _session.Close(original.Id);
            Assert.False(card.IsVisible);
            Assert.Empty(cards.OpenWindows);
        }
        finally { cards.CloseAll(); }
    }

    [AvaloniaFact]
    public async Task ImageCard_DecodesZoomsAndReleasesThePreviewOnClear()
    {
        var path = Path.Combine(Path.GetTempPath(), $"shelf-test-{Guid.NewGuid():N}.png");
        var cards = new FloatingCards(_session, _transfer);
        try
        {
            using (var bitmap = new SKBitmap(320, 180))
            using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 100))
            using (var file = File.Create(path))
                data.SaveTo(file);
            var image = ShelfItem.FromImage(path, isCached: false);
            _session.Current.Add([image]);
            cards.Show(image, preview: true);
            var card = Assert.Single(cards.OpenWindows);
            var photo = card.FindControl<ShelfImage>("Photo");
            Assert.NotNull(photo);
            using var frame = card.CaptureRenderedFrame();
            Assert.NotNull(frame);
            for (int i = 0; i < 100 && photo.Source is null && !photo.Failed; i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);

            Assert.NotNull(photo.Source);
            Assert.Equal("320 × 180", photo.Dimensions);
            Assert.Equal(TransferMode.Image, card.Model.CopyMode);
            Assert.Equal(TransferMode.Attachments, card.Model.DragMode);
            var fitWidth = photo.Width;
            card.Model.ZoomIn();
            Assert.True(photo.Width > fitWidth);
            card.Model.Fit();
            Assert.Equal(fitWidth, photo.Width);
            _session.Current.Clear();
            Assert.Null(photo.Source);
            Assert.Empty(cards.OpenWindows);
            Assert.True(File.Exists(path));
        }
        finally
        {
            cards.CloseAll();
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void Cards_CloseOnEscapeAndScopeShutdownWithoutDeletingItems()
    {
        var cards = new FloatingCards(_session, _transfer);
        var text = ShelfItem.FromText("first");
        var other = ShelfItem.FromText("second");
        _session.Current.Add([text, other]);
        try
        {
            cards.Show(text, preview: true);
            var card = Assert.Single(cards.OpenWindows);
            card.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Empty(cards.OpenWindows);
            cards.Show(text, preview: true);
            cards.Show(other, preview: true);
            Assert.Equal(2, cards.OpenWindows.Count);
            cards.CloseAll();
            cards.CloseAll();
            Assert.Empty(cards.OpenWindows);
            Assert.Equal(2, _session.Current.Items.Count);
        }
        finally { cards.CloseAll(); }
    }
}
