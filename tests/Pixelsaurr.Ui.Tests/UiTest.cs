using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.App.Views;
using Pixelsaurr.Core;
using Pixelsaurr.Imaging;

[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

namespace Pixelsaurr.Ui.Tests;

/// <summary>
/// The real window with its real layout, drawn in memory: no display, and nothing reaches the user's session.
/// Everything runs on the only UI thread there can be in a process, which is why these tests have their own project.
/// </summary>
public abstract class UiTest : IDisposable
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(UiTest));

    private readonly string _root = Directory.CreateTempSubdirectory("pixelsaurr-ui-").FullName;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();

    protected static Task OnUi(Action test) => Session.Dispatch(test, TestContext.Current.CancellationToken);

    protected AppServices CreateServices()
    {
        var environment = new Dictionary<string, string> { ["HOME"] = _root };
        var silent = new AudioDevicePlatform(
            _ => throw new InvalidOperationException("no microphone"), _ => throw new InvalidOperationException("no audio output"), () => []);
        return new AppServices(new AppPaths(k => environment.GetValueOrDefault(k), isWindows: false), new SkiaRasterCodec(), silent);
    }

    protected static (MainWindow Window, MainWindowViewModel Main) CreateWindow(AppServices services)
    {
        Localizer.Instance.SetLanguage(services.Settings.Language);

        // The first steps card covers a corner of the window until it is closed.
        services.Settings.GuideSeen = true;
        var window = new MainWindow();
        var main = new MainWindowViewModel(services, new DialogService(window));
        window.DataContext = main;
        return (window, main);
    }

    protected static void Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    protected static T Find<T>(Visual root, Func<T, bool>? pick = null)
        where T : Visual => root.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && (pick is null || pick(c)));

    protected static Point CenterOf(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    protected static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Settle();
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        Directory.Delete(_root, recursive: true);
    }
}
