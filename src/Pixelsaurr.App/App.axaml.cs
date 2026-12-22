using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.App.Views;
using Pixelsaurr.Core;
using Pixelsaurr.Core.Migration;
using Pixelsaurr.Imaging;

namespace Pixelsaurr.App;

public partial class App : Application
{
    /// <summary>Prints the render backend of the first frame and exits (used by tools/run-isolated.sh --gpu-check).</summary>
    private const string RenderInfoArgument = "--render-info";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = new AppPaths();
            Log.Initialize(paths.LogDirectory);
            InstallExceptionHandlers();

            var lienzo = OpenLienzoData(paths);
            lienzo?.CopySettings();
            var services = new AppServices(paths, new SkiaRasterCodec());
            Localizer.Instance.SetLanguage(services.Settings.Language);
            ThemeService.Apply(services.Settings.Theme);

            var args = desktop.Args ?? [];
            var renderInfoOnly = args.Contains(RenderInfoArgument);
            if (renderInfoOnly)
            {
                RenderInfo.Detected += backend =>
                {
                    Console.WriteLine(backend);
                    desktop.Shutdown();
                };
            }

            var window = new MainWindow();
            var dialogs = new DialogService(window);
            var viewModel = new MainWindowViewModel(services, dialogs);
            window.DataContext = viewModel;
            _ = new WindowMemory(window, () => services.Settings);
            desktop.MainWindow = window;
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            desktop.Exit += (_, _) => Shutdown(viewModel, services);

            window.Opened += async (_, _) =>
            {
                if (renderInfoOnly)
                {
                    return;
                }

                _ = Task.Run(() =>
                {
                    try
                    {
                        services.UnfinishedExports.CleanUp();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Log.Error("Cleaning up unfinished exports", ex);
                    }
                });
                viewModel.Autosave.Start(services.Settings.AutosaveIntervalSeconds);
                await viewModel.ShowStartupWarningsAsync();
                if (lienzo is not null)
                {
                    await viewModel.CopyLienzoDataAsync(lienzo);
                }

                await viewModel.RecoverAsync();
                await viewModel.OpenPathsAsync(args);
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static LienzoData? OpenLienzoData(AppPaths paths)
    {
        try
        {
            return new LienzoData(paths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Preparing to copy the data of Lienzo", ex);
            return null;
        }
    }

    private static void Shutdown(MainWindowViewModel viewModel, AppServices services)
    {
        viewModel.Autosave.Dispose();
        services.SaveSettings();
        services.Dispose();
    }

    private static void InstallExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Unhandled exception (fatal)", (Exception)e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true;
            if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
            {
                _ = MessageWindow.ShowAsync(owner, Localizer.Instance["Error_Title"], ErrorMessages.Unexpected(e.Exception));
            }
        };
    }
}
