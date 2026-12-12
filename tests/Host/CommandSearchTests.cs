using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MioKit.Sdk;
using MioKit.Shelf.Host;

namespace MioKit.Shelf.Tests.Host;

[Collection("Shelf SDK")]
public sealed class CommandSearchTests
{
    [AvaloniaFact]
    public async Task SearchReturnsOnlyMatchingCommandAndPreservesInvocationContext()
    {
        var design = typeof(Design).GetProperty(nameof(Design.IsDesignMode))!;
        var previous = Design.IsDesignMode;
        // The host normally supplies this SDK service. Exact matches let us test the
        // plugin's routing of names and aliases independently of fuzzy ranking.
        var matcher = typeof(SearchHelper).GetProperty("TextMatcher", BindingFlags.NonPublic | BindingFlags.Static)!;
        var oldMatcher = matcher.GetValue(null);
        try
        {
            design.SetValue(null, true);
            matcher.SetValue(null, ShelfPluginTests.Stub.For<ITextMatcher>((_, args) =>
                Equals(args[0], args[1]) ? TextMatchResult.Success(TextMatchType.Exact, []) : TextMatchResult.Failure()));
            var group = CreateGroup();
            var token = TestContext.Current.CancellationToken;
            var snapshot = new InvocationSnapshot();
            var queries = ShelfCommands.Catalog.SelectMany(spec => new[] { (spec.Id, spec.Name), (spec.Id, spec.Alias) });
            foreach (var (id, query) in queries)
            {
                var results = new Results();
                var request = new SearchRequest { SearchText = query, Context = snapshot };
                await group.SearchAsync(request, results, token);
                var result = Assert.Single(results);
                Assert.Equal(id, result.OwnerObject.Id);
                Assert.Same(request, result.Request);
                Assert.True(result.MatchResult.IsSuccess);
                Assert.Contains(query, result.Title);
                Assert.Same(snapshot, InvokeContext.FromSearchBox(result).Context);
            }
            var empty = new Results();
            await group.SearchAsync(new SearchRequest { SearchText = "" }, empty, token);
            await group.SearchAsync(new SearchRequest { SearchText = "未匹配的命令" }, empty, token);
            Assert.Empty(empty);
        }
        finally
        {
            matcher.SetValue(null, oldMatcher);
            design.SetValue(null, previous);
        }
    }

    [AvaloniaFact]
    public async Task CancelledSearchAddsNoResults()
    {
        var design = typeof(Design).GetProperty(nameof(Design.IsDesignMode))!;
        var previous = Design.IsDesignMode;
        try
        {
            design.SetValue(null, true);
            var group = CreateGroup();
            var results = new Results();
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var request = new SearchRequest { SearchText = "shelf" };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await group.SearchAsync(request, results, cancelled.Token));
            Assert.Empty(results);
        }
        finally { design.SetValue(null, previous); }
    }

    private static ShelfCommands CreateGroup()
    {
        var group = new ShelfCommands(ShelfConst.GroupId);
        foreach (var spec in ShelfCommands.Catalog)
        {
            var item = new ShelfCommand(spec.Id);
            item.SetName(spec.Name);
            item.SetAliasName([spec.Alias]);
            item.SetParent(group);
        }
        return group;
    }

    private sealed class Results : List<SearchResult>, IWriteOnlyResultList<SearchResult>
    {
        public bool IsEmpty => Count == 0;
        public List<SearchResult> ToList() => [.. this];
    }
}
