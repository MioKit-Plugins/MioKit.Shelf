using MioKit.Shelf.Host;
using MioKit.Shelf.Transfer;
using MioKit.Shelf.Storage;

namespace MioKit.Shelf;

public sealed class ShelfRegister : RegisterBase<ShelfRegister>
{
    public override void RegisterService(ContainerBuilder builder, IServiceCollection services)
    {
        var plugin = new ShelfPlugin();
        builder.RegisterInstance(plugin).As<IPlugin>().Keyed<IPlugin>(ShelfConst.PluginId).AsSelf();
        builder.RegisterType<ShelfCommands>().AsSelf();
        builder.RegisterType<ShelfCommand>().AsSelf();
        builder.Register(_ => new ShelfTransfer(plugin.Context.PluginDataPath)).SingleInstance();
        builder.Register(_ => new ShelfStore(plugin.Context.PluginDataPath)).SingleInstance();
        builder.RegisterType<ShelfRuntime>().AsSelf().As<IPluginLifecycleComponent>().SingleInstance();
    }
}
