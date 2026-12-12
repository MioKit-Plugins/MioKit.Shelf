using Avalonia.Threading;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Host;

internal sealed class ShelfRuntime(
    ShelfPlugin plugin, ShelfTransfer transfer, ShelfStore store,
    IToastService toast, IMouseHook mouse) : IPluginLifecycleComponent
{
    private ShelfDesktop? _desktop;

    public Task StartAsync(CancellationToken cancellationToken) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        if (_desktop != null) return;
        var desktop = new ShelfDesktop(transfer, store, false, Feedback, mouse);
        try
        {
            await desktop.StartAsync(cancellationToken);
            _desktop = desktop;
        }
        catch (Exception ex)
        {
            plugin.Context.Logger.Error(ex, "中转站启动失败");
            await desktop.StopAsync();
            throw;
        }
    });

    public Task StopAsync(CancellationToken cancellationToken) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        var desktop = _desktop;
        _desktop = null;
        if (desktop == null) return;
        try { await desktop.StopAsync(); }
        catch (Exception ex)
        {
            plugin.Context.Logger.Error(ex, "中转站保存或清理失败");
            throw;
        }
    });

    public void Open() => Dispatcher.UIThread.Post(() =>
    {
        try { _desktop?.Show(ShelfFilter.All); }
        catch (Exception ex) { Feedback("无法打开中转站。", ex); }
    });

    public Task ExecuteAsync(string id, InvocationSnapshot? snapshot, CancellationToken token)
        => Dispatcher.UIThread.InvokeAsync(() =>
            _desktop?.ExecuteAsync(id, snapshot, token)
            ?? Task.FromException(new InvalidOperationException("中转站未就绪。")));

    private void Feedback(string message, Exception? error)
    {
        if (error != null)
            plugin.Context.Logger.Warning(error, "中转站操作未完成");
        toast.Show(message, error == null ? ToastLevel.Info : ToastLevel.Warning);
    }
}
