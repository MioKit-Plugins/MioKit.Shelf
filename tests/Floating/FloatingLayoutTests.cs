using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Floating;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Tests.Floating;

public sealed class FloatingLayoutTests
{
    [AvaloniaTheory]
    [InlineData(ShelfKind.File)]
    [InlineData(ShelfKind.Image)]
    [InlineData(ShelfKind.Text)]
    public void LongFeedbackLeavesContentFocusAndButtonsInPlaceAtMinimumSize(ShelfKind kind)
    {
        var session = new ShelfSession();
        var cards = new FloatingCards(session, new ShelfTransfer(Path.GetTempPath()));
        var item = kind switch
        {
            ShelfKind.Text => ShelfItem.FromText(string.Concat(Enumerable.Repeat("可选择的长文。\n", 40))),
            ShelfKind.Image => ShelfItem.FromImage(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png"), false),
            _ => ShelfItem.FromPath(@"D:\资料\图文说明与文件名超长时仍需要可以定位的文档.pdf")
        };
        session.Current.Add([item]);
        try
        {
            cards.Show(item, preview: true);
            var card = Assert.Single(cards.OpenWindows);
            card.Width = card.MinWidth;
            card.Height = card.MinHeight;
            card.UpdateLayout();
            Assert.True(card.CanPin);
            Assert.False(card.CanMaximize);
            Assert.False(card.CanMinimize);
            var region = card.FindControl<Control>(kind switch
            {
                ShelfKind.Text => "TextViewport",
                ShelfKind.Image => "ImageHost",
                _ => "Files"
            })!;
            var copy = card.FindControl<Button>("CopyButton")!;
            var message = card.FindControl<TextBlock>("Feedback")!;
            Assert.True(copy.Focus());
            if (region is ScrollViewer text) text.Offset = new Vector(0, 36);
            card.UpdateLayout();
            var offset = (region as ScrollViewer)?.Offset;
            if (kind == ShelfKind.Text) Assert.True(offset?.Y > 0);
            var contentArea = Area(region);
            var buttonArea = Area(copy);
            Assert.True(contentArea.Height > 0);
            Assert.True(buttonArea.Right <= card.ClientSize.Width);
            Assert.Equal(1, message.MaxLines);
            const string error = "暂时无法访问这份材料，请检查文件是否已移动或重命名，重新选择后再试。";
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                card.RequestedThemeVariant = theme;
                foreach (var feedback in new[] { error, "已复制", "" })
                {
                    card.Model.Message = feedback;
                    card.UpdateLayout();
                    Assert.Equal(feedback, AutomationProperties.GetName(message));
                    Assert.Equal(feedback, ToolTip.GetTip(message));
                    Assert.Equal(contentArea, Area(region));
                    Assert.Equal(buttonArea, Area(copy));
                    Assert.True(copy.IsFocused);
                    Assert.Equal(offset, (region as ScrollViewer)?.Offset);
                }
            }

            Rect Area(Control control) => new(control.TranslatePoint(default, card)!.Value, control.Bounds.Size);
        }
        finally { cards.CloseAll(); }
    }
}
