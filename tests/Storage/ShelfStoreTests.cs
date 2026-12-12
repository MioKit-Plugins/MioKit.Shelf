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

    [Theory]
    [InlineData("""{"Settings":{"Restore":false},"Session":null}""")]
    [InlineData("""{"Version":1,"Session":null}""")]
    [InlineData("""{"Version":1,"Settings":{},"Session":null}""")]
    [InlineData("""{"Version":1,"Settings":{"Restore":false}}""")]
    [InlineData("""{"Version":1,"Settings":{"Restore":true,"Restore":false},"Session":null}""")]
    public async Task MissingOrDuplicateFieldsCannotBecomeEmptySession(string json)
    {
        await File.WriteAllTextAsync(FilePath, json, Token);
        var store = new ShelfStore(_folder);
        await Assert.ThrowsAsync<JsonException>(() => store.LoadAsync(_ => false, Token));
        Assert.Equal(json, await File.ReadAllTextAsync(FilePath, Token));
    }

    [Fact]
    public async Task RejectsUnknownVersionAndContradictoryRestoreSettings()
    {
        var store = new ShelfStore(_folder);
        var snapshot = new ShelfSession().Capture();
        StoredShelf[] invalid =
        [
            new(new(), null, Version: 2),
            new(new(Restore: true), null),
            new(new(Restore: false), snapshot)
        ];
        foreach (var data in invalid)
        {
            await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(data), Token);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync(_ => false, Token));
        }
    }

    [Fact]
    public async Task CacheIdentityCannotBeDowngradedToAnUntrackedReference()
    {
        var store = new ShelfStore(_folder);
        var session = new ShelfSession();
        var path = Path.Combine(_folder, "screenshot.png");
        session.Current.Add([ShelfItem.FromImage(path, isCached: false)]);
        await store.SaveAsync(new(Restore: true), session.Capture(), Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync(p => p == path, Token));
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            store.LoadAsync(_ => throw new FileNotFoundException(), Token));
    }

    [Fact]
    public async Task IncompleteSaveCannotReplacePreviouslyRecoverableSnapshot()
    {
        var store = new ShelfStore(_folder);
        var session = new ShelfSession();
        session.Current.Add([ShelfItem.FromText("保留内容")]);
        var snapshot = session.Capture();
        var settings = new ShelfSettings(Restore: true);
        await store.SaveAsync(settings, snapshot, Token);
        var original = await File.ReadAllBytesAsync(FilePath, Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings, null, Token));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.SaveAsync(settings, snapshot with { CurrentId = Guid.Empty }, Token));
        Assert.Equal(original, await File.ReadAllBytesAsync(FilePath, Token));
        Assert.Single(Directory.GetFiles(_folder));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
