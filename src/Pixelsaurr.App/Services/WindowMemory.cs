using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.App.Services;

/// <summary>Opens the main window where it was left, and notes where it is in the settings (docs/DECISIONS.md D-047).</summary>
public sealed class WindowMemory
{
    private readonly Window _window;
    private readonly Func<AppSettings> _settings;
    private readonly DispatcherTimer _settled;
    private WindowPlacement? _normal;
    private bool _isMaximized;
    private bool _checksRestoredSize;

    /// <param name="settings">Asked each time: saving the preferences replaces the object.</param>
    public WindowMemory(Window window, Func<AppSettings> settings)
    {
        _window = window;
        _settings = settings;

        // While maximizing, the new size can arrive before the new state: it is only read once everything is still.
        _settled = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => Remember());
        _settled.Stop();
        Restore();
        window.PositionChanged += (_, _) => Wait();
        window.SizeChanged += (_, _) => Wait();
        window.PropertyChanged += OnPropertyChanged;
        window.Closing += (_, _) => Remember();
        window.Closed += (_, _) => _settled.Stop();
    }

    private void Restore()
    {
        if (_settings().Window is not { } saved)
        {
            return;
        }

        var screens = _window.Screens.All.Select(s => new ScreenArea(
            new Core.Raster.PixelRect(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height), s.Scaling, s.IsPrimary)).ToList();
        var place = saved.FitTo(screens, _window.MinWidth, _window.MinHeight);
        _window.WindowStartupLocation = WindowStartupLocation.Manual;
        _window.Position = new PixelPoint(place.X, place.Y);
        (_window.Width, _window.Height) = (place.Width, place.Height);
        _normal = place;
        _isMaximized = _checksRestoredSize = saved.IsMaximized;
        if (saved.IsMaximized)
        {
            _window.WindowState = WindowState.Maximized;
        }
    }

    private void Wait()
    {
        _settled.Stop();
        _settled.Start();
    }

    private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Window.WindowStateProperty)
        {
            return;
        }

        // A window that opened maximized never had its normal size on the screen, and not every system gives it back.
        if (_window.WindowState == WindowState.Normal && _checksRestoredSize)
        {
            _checksRestoredSize = false;
            if (_normal is { } normal)
            {
                (_window.Width, _window.Height) = (normal.Width, normal.Height);
            }
        }

        Wait();
    }

    private void Remember()
    {
        _settled.Stop();
        if (_window.WindowState == WindowState.Normal)
        {
            var (position, size) = (_window.Position, _window.ClientSize);
            _normal = new WindowPlacement(position.X, position.Y, size.Width, size.Height, false);
        }

        if (_window.WindowState != WindowState.Minimized)
        {
            _isMaximized = _window.WindowState == WindowState.Maximized;
        }

        if (_normal is { IsValid: true } place)
        {
            _settings().Window = place with { IsMaximized = _isMaximized };
        }
    }
}
