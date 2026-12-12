using Avalonia.Headless.XUnit;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Panel;
using MioKit.Shelf.Transfer;

namespace MioKit.Shelf.Tests.Panel;

public sealed class OrderedCollectionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static Task<IReadOnlyList<ShelfItem>> Text(string value)
        => Task.FromResult<IReadOnlyList<ShelfItem>>([ShelfItem.FromText(value)]);

    [AvaloniaFact]
    public async Task CapturesCommitInInvocationOrderEvenWhenTheSourceIsSlow()
    {
        var session = new ShelfSession();
        using var vm = new ShelfPanelViewModel(session, new ShelfTransfer(Path.GetTempPath()));
        var slow = new TaskCompletionSource<IReadOnlyList<ShelfItem>>();
        var first = vm.CollectInOrderAsync(slow.Task, Token);
        var second = vm.CollectInOrderAsync(Text("后来收取的文字"), Token);
        Assert.False(second.IsCompleted);
        Assert.Empty(vm.Board.Items);
        var original = vm.Board;
        session.Create("其他工作");
        await vm.CollectInOrderAsync(Text("独立任务"), Token);
        Assert.Equal("独立任务", Assert.Single(vm.Board.Items).Text);
        slow.SetResult([ShelfItem.FromImage(@"C:\Mocks\slow.png", false)]);
        await Task.WhenAll(first, second);
        Assert.Equal([ShelfKind.Image, ShelfKind.Text], original.Items.Select(i => i.Kind));
        Assert.Equal("独立任务", vm.Single?.Item.Text);
    }

    [AvaloniaFact]
    public async Task FailedOrAbandonedCaptureDoesNotPoisonFollowingCaptures()
    {
        var session = new ShelfSession();
        using var vm = new ShelfPanelViewModel(session, new ShelfTransfer(Path.GetTempPath()));
        var slow = new TaskCompletionSource<IReadOnlyList<ShelfItem>>();
        var first = vm.CollectInOrderAsync(slow.Task, Token);
        var second = vm.CollectInOrderAsync(Text("成功"), Token);
        slow.SetException(new IOException("不可读"));
        await Assert.ThrowsAsync<IOException>(() => first);
        await second;
        var original = session.Current;
        var other = session.Create("即将关闭");
        var pending = new TaskCompletionSource<IReadOnlyList<ShelfItem>>();
        var abandoned = vm.CollectInOrderAsync(pending.Task, Token);
        session.Close(other.Id);
        pending.SetResult([ShelfItem.FromText("不应该出现在其他站")]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => abandoned);
        Assert.Same(original, vm.Board);
        Assert.Equal("成功", Assert.Single(original.Items).Text);
    }
}
