using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MioKit.Sdk;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Storage;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Tests.Desktop;

public sealed class ShakeTests
{
    private static MouseEventArgs Left(int x) => new(x, 12, 0, false, new Keys(new[] { MouseKey.Left }), MouseKey.Left, false);

    [AvaloniaFact]
    public async Task InputIsPassiveAndDisablingResetsTheGesture()
    {
        var shown = 0;
        var dismissed = 0;
        var input = new ShakeInput(_ => shown++, () => dismissed++);
        input.Enable(true);
        Assert.Equal(InputEventHandleResult.None, input.HandleDown(Left(0)));
        foreach (var x in new[] { 60, 0, 60 })
            Assert.Equal(InputEventHandleResult.None, input.HandleMove(Left(x)));
        input.Enable(false);
        input.Enable(true);
        foreach (var x in new[] { 0, 60, 0, 60, 0 })
            input.HandleMove(Left(x));
        await Drain();
        Assert.Equal(0, shown);
        input.HandleDown(Left(0));
        foreach (var x in new[] { 60, 0, 60, 0, 60, 0 })
            Assert.Equal(InputEventHandleResult.None, input.HandleMove(Left(x)));
        await Drain();
        Assert.Equal(1, shown);
        Assert.Equal(InputEventHandleResult.None, input.HandleUp(Left(0)));
        await Drain();
        Assert.Equal(1, dismissed);

        static async Task Drain() => await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.SystemIdle);
    }

    [AvaloniaFact]
    public async Task HookIsOptInAndRemovedOnStop()
    {
        var directory = Directory.CreateTempSubdirectory("Shelf-Shake-");
        var hook = new MouseHook();
        var desktop = new ShelfDesktop(new ShelfTransfer(directory.FullName), new ShelfStore(directory.FullName),
            true, (_, _) => { }, hook);
        try
        {
            await desktop.StartAsync(TestContext.Current.CancellationToken);
            Assert.Null(hook.Registered);
            desktop.Configure(desktop.Settings with { Shake = true });
            var handler = Assert.IsType<ShakeInput>(hook.Registered);
            Assert.True(handler.IsEnableHandler);
            desktop.Configure(desktop.Settings with { KeepOpen = true });
            Assert.Same(handler, hook.Registered);
            desktop.Configure(desktop.Settings with { Shake = false });
            Assert.Null(hook.Registered);
            Assert.False(handler.IsEnableHandler);
            desktop.Configure(desktop.Settings with { Shake = true });
            Assert.Same(handler, hook.Registered);
        }
        finally
        {
            await desktop.StopAsync();
            directory.Delete(true);
        }
        Assert.Null(hook.Registered);
    }

    private sealed class MouseHook : IMouseHook
    {
        public IMouseInputHandler? Registered { get; private set; }
        public bool IsRunning => true;
        public Task StartAsync(CancellationToken token) => throw new NotSupportedException();
        public Task StopAsync(CancellationToken token) => throw new NotSupportedException();

        public void RegisterHandler(IMouseInputHandler handler)
        {
            Assert.Null(Registered);
            Registered = handler;
        }

        public void UnregisterHandler(IMouseInputHandler handler)
        {
            Assert.Same(Registered, handler);
            Registered = null;
        }
    }
}
