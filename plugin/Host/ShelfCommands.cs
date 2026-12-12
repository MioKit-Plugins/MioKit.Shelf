namespace MioKit.Shelf.Host;

[EavType(ShelfConst.GroupTypeId)]
public sealed class ShelfCommands(string id) : MioObject(id), ISearchableFeature
{
    public override Guid MioType => ShelfConst.GroupType;
    internal sealed record Spec(string Id, string Name, string Alias, string Description);

    internal static readonly Spec[] Catalog =
    [
        new(ShelfConst.Open, "悬浮中转站", "shelf", "打开全部材料，按需复制或拖出"),
        new(ShelfConst.Files, "文件中转站", "shelf files", "查看暂存的文件与文件夹"),
        new(ShelfConst.Text, "文本中转站", "shelf text", "选择、排序或合并暂存的文字"),
        new(ShelfConst.Images, "图片中转站", "shelf images", "查看截图，复制图像或拖出附件"),
        new(ShelfConst.CaptureFiles, "暂存选中文件", "shelf add files", "将资源管理器选中项加入中转站"),
        new(ShelfConst.CaptureClipboard, "暂存剪贴板", "shelf add", "将本次复制的文字、截图或文件加入中转站"),
        new(ShelfConst.CopyNext, "中转站复制下一条", "shelf next", "按当前站的顺序逐条复制，回到目标窗口按 Ctrl+V"),
        new(ShelfConst.ToggleHandle, "显示或隐藏中转站把手", "shelf handle", "在屏幕边缘接收拖放内容")
    ];

    public ValueTask SearchAsync(SearchRequest request, IWriteOnlyResultList<SearchResult> results, CancellationToken token)
    {
        if (!request.IsEmptyText)
        {
            foreach (var command in this.GetDescendants<ShelfCommand>())
            {
                token.ThrowIfCancellationRequested();
                if (command.TryMatch(request.SearchText!, out var match, out var title))
                    results.Add(new SearchResult(request, command) { Title = title, MatchResult = match!.Value });
            }
        }
        return ValueTask.CompletedTask;
    }
}

[PluginAccess(typeof(ShelfRegister), typeof(ShelfPlugin))]
[EavType(ShelfConst.CommandTypeId)]
public sealed partial class ShelfCommand : MioObject, IInvokeFeature, IHotkeyFeature, IAliasNameFeature,
    IPinnedFeature, IInvocationPresentationFeature
{
    public ShelfCommand(string id) : base(id)
    {
        PreloadPropertySource =
        [
            .. PreloadPropertySource, HotkeyExtension.HotkeyProperty, AliasNameExtension.AliasNameProperty,
            PinnedExtension.IsPinnedProperty, PinnedExtension.PinnedOrderProperty
        ];
    }

    public override Guid MioType => ShelfConst.CommandType;

    public InvocationPresentation GetPresentation(InvocationPresentationRequest request)
        => new() { Interaction = InvocationInteraction.CompleteBeforeExecution };

    public Task InvokeAsync(InvokeContext context)
    {
        var runtime = PluginContext?.GetRequiredService<ShelfRuntime>()
            ?? throw new InvalidOperationException("中转站未启用。");
        return runtime.ExecuteAsync(Id, context.Context, context.CancellationToken);
    }
}
