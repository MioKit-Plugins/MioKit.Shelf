using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Floating;

/// <summary>Tracks only this plugin scope's open cards. A card follows its original board.</summary>
public sealed class FloatingCards(ShelfSession session, ShelfTransfer transfer)
{
    private readonly HashSet<FloatingWindow> _open = [];
    internal IReadOnlyCollection<FloatingWindow> OpenWindows => _open;

    public void Show(ShelfItem item, bool preview)
    {
        Dispatcher.UIThread.VerifyAccess();
        var board = session.Current;
        var current = board.Items.FirstOrDefault(i => i.Id == item.Id);
        if (current is null)
            return;

        foreach (var open in _open)
        {
            if (open.Model.BoardId != board.Id || open.Model.Item.Id != item.Id)
                continue;
            if (open.WindowState == WindowState.Minimized)
                open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }

        void Prepare(FloatingWindow card)
        {
            card.Initialize(new FloatingCardModel(board, current), transfer, preview);
            Position(card);
            card.Closed += OnClosed;
            if (_open.Count == 0)
                session.Changed += OnSessionChanged;
            _open.Add(card);
        }

        if (preview)
        {
            var card = new FloatingWindow();
            Prepare(card);
            card.Show();
        }
        else
        {
            var key = $"{ShelfConst.PluginId}.float.{board.Id:N}.{item.Id:N}";
            WindowManager.ShowUniqueWindow<FloatingWindow>(key, Prepare);
        }
    }

    private void Position(FloatingWindow card)
    {
        var cursor = Placement.Cursor();
        if ((card.Screens.ScreenFromPoint(cursor) ?? card.Screens.Primary) is not { } screen)
            return;
        var area = screen.WorkingArea;
        var size = PixelSize.FromSize(new Size(card.Width, card.Height), screen.Scaling);
        var start = Placement.Beside(area, size, cursor, (int)(14 * screen.Scaling));
        // Expose the title bars of earlier cards opened from the same point.
        int step = (int)(40 * screen.Scaling);
        if (area.Bottom - size.Height - start.Y < start.Y - area.Y)
            step = -step;
        var next = start;
        for (int i = 0; i < _open.Count; i++)
        {
            if (!_open.Any(w => Math.Abs(w.Position.X - next.X) < size.Width &&
                                Math.Abs(w.Position.Y - next.Y) < Math.Abs(step)))
                break;
            next = new PixelPoint(start.X,
                Math.Clamp(next.Y + step, area.Y, Math.Max(area.Y, area.Bottom - size.Height)));
        }
        card.WindowStartupLocation = WindowStartupLocation.Manual;
        card.Position = next;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        // Refresh against the original board even when it is no longer active.
        foreach (var card in _open.ToArray())
        {
            var board = session.Boards.FirstOrDefault(b => b.Id == card.Model.BoardId);
            if (board is null || !card.Model.Refresh(board))
                card.Close();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (sender is not FloatingWindow card)
            return;
        card.Closed -= OnClosed;
        _open.Remove(card);
        if (_open.Count == 0)
            session.Changed -= OnSessionChanged;
    }

    public void CloseAll()
    {
        Dispatcher.UIThread.VerifyAccess();
        foreach (var card in _open.ToArray())
            card.Close();
    }
}
