namespace Shelf;

public class ShelfRegister : RegisterBase<ShelfRegister>
{
    public override void RegisterService(ContainerBuilder builder, IServiceCollection services)
    {
        var plugin = new ShelfPlugin();

        builder.RegisterInstance(plugin)
            .As<IPlugin>()
            .Keyed<IPlugin>(ShelfConst.PluginId)
            .As(plugin.GetType());
    }
}
