using MioKit.Shelf.Host;

namespace MioKit.Shelf;

[EavType(ShelfConst.PluginTypeId)]
public sealed class ShelfPlugin() : PluginBase(ShelfConst.PluginId), IPluginMainWindowFeature
{
    public override Guid MioType => ShelfConst.PluginType;

    protected override async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        var provider = Context.GetRequiredService<IMioDataProvider>();
        var group = this.FindFirstDescendant<ShelfCommands>(item => item.Id == ShelfConst.GroupId);
        if (group == null)
        {
            // SDK 1.3.2 expects an existing row when ensuring a subtree.
            group = await provider.QueryObjectAsync<ShelfCommands>(ShelfConst.GroupId, true, true);
            if (group == null)
            {
                group = new ShelfCommands(ShelfConst.GroupId);
                group.SetName("悬浮中转站");
                await provider.StoreAsync(group);
            }
            group.SetParent(this);
        }
        await EnsureTreeLoadedAsync<ShelfCommands>(ShelfConst.GroupId);

        // Existing nodes retain their personal aliases, hotkeys and pin settings.
        foreach (var spec in ShelfCommands.Catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.FindFirstDescendant<ShelfCommand>(x => x.Id == spec.Id) != null)
                continue;

            var command = await provider.QueryObjectAsync<ShelfCommand>(spec.Id, true, true);
            if (command == null)
            {
                command = new ShelfCommand(spec.Id);
                command.SetName(spec.Name);
                command.SetDescription(spec.Description);
                command.SetAliasName([spec.Alias]);
                await provider.StoreAsync(command);
            }
            command.SetParent(group);
        }
    }

    public void OpenPluginMainWindow() => Context.GetRequiredService<ShelfRuntime>().Open();

    public override ValueTask<PluginDataCleanupPlan> CreateDataCleanupPlanAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(new PluginDataCleanupPlan
        {
            AdditionalEavRootObjectIds = []
        });
}
