using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using AuthZ.App.ViewModels;
using AuthZ.App.Views;
using AuthZ.Core.Icons;
using AuthZ.Core.Security;
using AuthZ.Core.Storage;
using AuthZ.Core.SystemServices;

namespace AuthZ.App;

public partial class App : Application
{
    private HttpClient? _httpClient;
    private HttpClient? _updaterDownloadHttpClient;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            string? screenshotDir = null;
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (args[i].Equals("--capture-screenshots", StringComparison.OrdinalIgnoreCase))
                {
                    screenshotDir = args[i + 1];
                    break;
                }
            }

            var isPreviewMode = !string.IsNullOrWhiteSpace(screenshotDir);
            var paths = isPreviewMode
                ? new PortablePaths(Path.Combine(Path.GetTempPath(), $"AuthZ_Preview_{Guid.NewGuid():N}"))
                : new PortablePaths();

            var redactor = new SecretRedactor();
            Program.ActiveRedactor = redactor;

            var store = new VaultStore(paths, redactor);
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            _updaterDownloadHttpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var updater = new PortableUpdaterService(_httpClient, _updaterDownloadHttpClient, paths);
            var faviconService = new FaviconService(_httpClient, paths);

            var vm = new MainWindowViewModel(paths, store, redactor, updater, faviconService);
            var mainWindow = new MainWindow(vm);
            desktop.MainWindow = mainWindow;

            if (isPreviewMode)
            {
                vm.LoadDemoAccountsInMemoryForPreview();
                mainWindow.Opened += async (_, _) =>
                {
                    await mainWindow.CaptureShowcaseScreenshotsAsync(screenshotDir!);
                    desktop.Shutdown();
                };
            }
            else if (Program.InstanceGuard is not null)
            {
                Program.InstanceGuard.ActivationRequested += () => mainWindow.BringToFrontFromSecondInstance();
            }

            desktop.Exit += (_, _) =>
            {
                vm.Dispose();
                _httpClient?.Dispose();
                _updaterDownloadHttpClient?.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
