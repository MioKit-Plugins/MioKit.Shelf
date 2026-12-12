using Avalonia;
using Avalonia.Headless;
using Ti.Avalonia.Shadcn;

[assembly: AvaloniaTestApplication(typeof(MioKit.Shelf.Tests.HeadlessApp))]

namespace MioKit.Shelf.Tests;

public sealed class HeadlessApp : Application
{
    public override void Initialize() => Styles.Add(new ShadTheme());

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<HeadlessApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
