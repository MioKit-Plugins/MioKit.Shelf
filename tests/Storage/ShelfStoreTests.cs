using System.Text.Json;
using MioKit.Shelf.Domain;
using MioKit.Shelf.Storage;

namespace MioKit.Shelf.Tests.Storage;

public sealed class ShelfStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ShelfStore-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string FilePath => Path.Combine(_folder, "shelf.json");

    [Fact]
    public async Task DefaultSessionNeverWritesContentAndSwitchOffRemovesPriorSnapshot()
    {
        var store = new ShelfStore(_folder);
        var session = new ShelfSession();
        session.Current.Add([ShelfItem.FromText("confidential")]);
        Assert.Null((await store.LoadAsync(_ => false, Token)).Session);
        await store.SaveAsync(new(Restore: true), session.Capture(), Token);
        Assert.Contains("confidential", await File.ReadAllTextAsync(FilePath, Token));
        await store.SaveAsync(new(LeftEdge: true, EdgeRatio: 8), session.Capture(), Token);
        Assert.DoesNotContain("confidential", await File.ReadAllTextAsync(FilePath, Token));
        var read = await store.LoadAsync(_ => false, Token);
        Assert.Null(read.Session);
        Assert.True(read.Settings.LeftEdge);
        Assert.Equal(1, read.Settings.EdgeRatio);
    }

    [Fact]
    public async Task MixedSelectionSurvivesRestartAndRejectsForeignCacheNames()
    {
        var store = new ShelfStore(_folder);
        var session = new ShelfSession();
        var imagePath = Path.Combine(_folder, "sample.png");
        session.Create("工单").Add([ShelfItem.FromText("缩进\n  字"), ShelfItem.FromImage(imagePath)], true);
        await store.SaveAsync(new(Restore: true), session.Capture(), Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync(_ => false, Token));
        var restored = new ShelfSession();
        restored.Restore((await store.LoadAsync(path => path == imagePath, Token)).Session!);
        Assert.Equal(2, restored.Boards.Count);
        Assert.Equal("工单", restored.Current.Name);
        Assert.Equal(session.Current.Items.ToArray(), restored.Current.Items);
    }

    [Fact]
    public async Task InvalidDataAndCancellationDoNotReplacePreviousContent()
    {
        var store = new ShelfStore(_folder);
        await File.WriteAllTextAsync(FilePath, "invalid", Token);
        await Assert.ThrowsAsync<JsonException>(() => store.LoadAsync(_ => true, Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(new(), null, new(true)));
        Assert.Equal("invalid", await File.ReadAllTextAsync(FilePath, Token));
        Assert.Single(Directory.GetFiles(_folder));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
