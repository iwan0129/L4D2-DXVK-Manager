using System.IO;
using System.Threading;
using System.Windows;
using DXVKManager.Core.Diagnostics;
using DXVKManager.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DXVKManager.Desktop;

public partial class App : System.Windows.Application
{
    private static Mutex? _singleInstance;
    private bool _shutdownRequested;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string mutexName = $"DXVKManager.{Environment.UserDomainName}.{Environment.UserName}";
        _singleInstance = new Mutex(true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            BoundedFileLogger.Append(LogPath, "Another instance is already running; exiting.");
            Shutdown();
            return;
        }

        BoundedFileLogger.Append(LogPath, $"Startup pid={Environment.ProcessId}");

        var services = new ServiceCollection();
        services.AddWindowsFormsBlazorWebView();
        services.AddSingleton<PatchService>();
        services.AddSingleton<SettingsService>();

        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<SettingsService>().Load();
        provider.GetRequiredService<PatchService>().SyncForcedWindowedAtStartup();

        var window = new MainWindow(provider, provider.GetRequiredService<SettingsService>());
        window.Closed += (_, _) => RequestShutdown();
        MainWindow = window;
        window.Show();

        DispatcherUnhandledException += (_, args) =>
        {
            BoundedFileLogger.Append(LogPath, $"Unhandled: {args.Exception}");
            args.Handled = true;
            System.Windows.MessageBox.Show(args.Exception.Message, "L4D2 DXVK Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
    }

    private void RequestShutdown()
    {
        if (_shutdownRequested)
        {
            return;
        }

        _shutdownRequested = true;
        BoundedFileLogger.Append(LogPath, "Shutdown.");
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        _singleInstance = null;
    }

    private static string LogPath => Path.Combine(SettingsService.DataDirectory, "startup.log");
}