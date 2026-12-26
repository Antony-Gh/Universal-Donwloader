using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using UniversalDownloader.Setup.Services;

namespace UniversalDownloader.Setup;

public partial class App : Application
{
    internal static SetupCliArguments LaunchOptions { get; set; } = new();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new SetupMainWindow(LaunchOptions);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
