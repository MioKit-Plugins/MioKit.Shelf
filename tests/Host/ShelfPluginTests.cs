using System.Reflection;
using Autofac;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using MioKit.Sdk;
using MioKit.Shelf.Desktop;
using MioKit.Shelf.Host;
using Serilog;

namespace MioKit.Shelf.Tests.Host;

// The SDK design store and service locator are process-wide.
[CollectionDefinition("Shelf SDK", DisableParallelization = true)]
public sealed class HostCollection;

[Collection("Shelf SDK")]
public sealed class ShelfPluginTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartsWithMissingOrExistingNodesAndReusesWindowAndHotkeys(bool preexisting)
    {
        var design = typeof(Design).GetProperty(nameof(Design.IsDesignMode))!;
        var current = typeof(MioAppContext).GetProperty(nameof(MioAppContext.Current))!;
        var previousDesign = Design.IsDesignMode;
        var previousApp = MioAppContext.Current;
        var register = ShelfRegister.Instance;
        var previousScope = register.ComponentContext;
        var folder = Directory.CreateTempSubdirectory("Shelf-Host-");
        try
        {
            // Use the SDK's in-memory design store. Supply the context properties that the
            // real plugin loader assigns before calling InitializeAsync.
            design.SetValue(null, true);
            var app = (MioAppContext)Activator.CreateInstance(typeof(MioAppContext), nonPublic: true)!;
            current.SetValue(null, app);
            using var log = new LoggerConfiguration().CreateLogger();
            typeof(MioAppContext).GetProperty(nameof(MioAppContext.FrameworkLogger))!.SetValue(app, log);
            var events = Stub.For<IMioEventBus>((m, _) => m.ReturnType == typeof(Task) ? Task.CompletedTask : null);
            typeof(MioAppContext).GetProperty(nameof(MioAppContext.EventBus))!.SetValue(app, events);

            var writes = new List<string>();
            var builder = new ContainerBuilder();
            builder.RegisterInstance(CreateProvider(preexisting, writes));
            builder.RegisterInstance(events);
            builder.RegisterInstance(Stub.For<IToastService>((_, _) => Guid.NewGuid()));
            builder.RegisterInstance(Stub.For<IMouseHook>((_, _) => null));
            register.RegisterService(builder, new ServiceCollection());
            using var scope = builder.Build();
            register.ComponentContext = scope;
            var plugin = Assert.IsType<ShelfPlugin>(scope.ResolveKeyed<IPlugin>(ShelfConst.PluginId));
            var ctx = Stub.For<IContext>((m, _) => m.Name switch
            {
                "get_Services" => scope,
                "get_Logger" => log,
                "get_PluginDataPath" => folder.FullName,
                _ => throw new NotSupportedException(m.Name)
            });
            typeof(PluginBase).GetProperty(nameof(PluginBase.Context))!.SetValue(plugin, ctx);
            typeof(PluginBase).GetProperty(nameof(PluginBase.Container))!.SetValue(plugin, scope);

            await VerifyLifecycleAsync(plugin, preexisting, writes);
        }
        finally
        {
            register.ComponentContext = previousScope!;
            current.SetValue(null, previousApp);
            design.SetValue(null, previousDesign);
            folder.Delete(true);
        }
    }

    private static async Task VerifyLifecycleAsync(ShelfPlugin plugin, bool preexisting, List<string> writes)
    {
        var token = TestContext.Current.CancellationToken;
        await plugin.InitializeAsync(token);
        await plugin.StartAsync(token);
        ShelfCommand command;
        var hotkey = new HotKeyInfo(HotKeyInfo.TypeExactMatch, [17, 90]);
        ShelfWindow? window;
        try
        {
            var commands = Assert.Single(plugin.GetDescendants<ShelfCommands>());
            Assert.Equal(ShelfConst.GroupId, commands.Id);
            var leaves = commands.GetDescendants<ShelfCommand>().ToArray();
            string[] expected =
            [
                ShelfConst.Open, ShelfConst.Files, ShelfConst.Images, ShelfConst.Text,
                ShelfConst.CaptureFiles, ShelfConst.CaptureClipboard, ShelfConst.CopyNext, ShelfConst.ToggleHandle
            ];
            Assert.Equal(expected.Order(), leaves.Select(item => item.Id).Order());
            Assert.All(leaves, node => Assert.True(node.IsAttachRootTree));
            command = Assert.Single(leaves, node => node.Id == ShelfConst.Open);
            Assert.Equal(preexisting ? "我的中转站" : "悬浮中转站", command.Name);
            Assert.Contains(preexisting ? "personal" : "shelf", command.GetAliasName()!);
            Assert.Equal(preexisting ? 7 : 9, writes.Count);
            Assert.Equal(writes.Count, writes.Distinct().Count());
            if (preexisting) Assert.Equal(hotkey.Value, command.GetHotkey()?.Value);
            else command.SetHotkey(hotkey);

            ((IPluginMainWindowFeature)plugin).OpenPluginMainWindow();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            window = WindowManager.GetExistWindow<ShelfWindow>(ShelfConst.Open);
            Assert.NotNull(window);
            Assert.True(window.IsVisible);
            await command.InvokeAsync(InvokeContext.FromHotKey(new InvocationSnapshot()));
            Assert.Same(window, WindowManager.GetExistWindow<ShelfWindow>(ShelfConst.Open));
        }
        finally { await plugin.StopAsync(token); }
        Assert.False(window.IsVisible);

        await plugin.StartAsync(token);
        try
        {
            Assert.Single(plugin.GetDescendants<ShelfCommands>());
            var leaves = plugin.GetDescendants<ShelfCommand>().ToArray();
            Assert.Equal(8, leaves.Length);
            Assert.Equal(preexisting ? 7 : 9, writes.Count);
            var restored = Assert.Single(leaves, node => node.Id == ShelfConst.Open);
            Assert.Same(command, restored);
            Assert.Equal(hotkey.Value, restored.GetHotkey()?.Value);
            await restored.InvokeAsync(InvokeContext.FromHotKey(new InvocationSnapshot()));
            var next = WindowManager.GetExistWindow<ShelfWindow>(ShelfConst.Open);
            Assert.True(next?.IsVisible);
            Assert.NotSame(window, next);
        }
        finally { await plugin.StopAsync(token); }
    }

    private static IMioDataProvider CreateProvider(bool preexisting, List<string> writes)
    {
        var group = preexisting ? new ShelfCommands(ShelfConst.GroupId) : null;
        var saved = preexisting ? new ShelfCommand(ShelfConst.Open) : null;
        saved?.SetName("我的中转站");
        saved?.SetAliasName(["personal"]);
        saved?.SetHotkey(new HotKeyInfo(HotKeyInfo.TypeExactMatch, [17, 90]));
        return Stub.For<IMioDataProvider>((method, args) => method.Name switch
        {
            "QueryObjectAsync" when method.GetGenericArguments()[0] == typeof(ShelfCommands)
                => Task.FromResult(group),
            "QueryObjectAsync" => Task.FromResult((string)args[0]! == ShelfConst.Open ? saved : null),
            "StoreAsync" => Store((MioObject)args[0]!),
            "BatchLoadValueAsync" => Task.CompletedTask,
            _ => throw new NotSupportedException(method.Name)
        });

        Task<bool> Store(MioObject node)
        {
            if (node is ShelfCommand or ShelfCommands) writes.Add(node.Id);
            return Task.FromResult(true);
        }
    }

    public interface IContext : IPluginContext, IPluginServiceContext;

    public class Stub : DispatchProxy
    {
        private Func<MethodInfo, object?[], object?> _respond = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => _respond(targetMethod!, args ?? []);

        public static T For<T>(Func<MethodInfo, object?[], object?> respond) where T : class
        {
            var target = Create<T, Stub>();
            ((Stub)(object)target)._respond = respond;
            return target;
        }
    }
}
