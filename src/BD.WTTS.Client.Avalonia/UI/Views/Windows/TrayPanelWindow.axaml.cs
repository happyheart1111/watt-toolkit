using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace BD.WTTS.UI.Views.Windows;

sealed partial class TrayPanelWindow : Window
{
    readonly PixelPoint? anchor;
    readonly Action? restoreTrayFocus;
    bool closed;

    public TrayPanelWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => Dismiss();
    }

    internal TrayPanelWindow(TrayPanelViewModel viewModel, PixelPoint? anchor, Action? restoreTrayFocus) : this()
    {
        DataContext = viewModel;
        this.anchor = anchor;
        this.restoreTrayFocus = restoreTrayFocus;
        var screen = anchor is { } point ? Screens.ScreenFromPoint(point) ?? Screens.Primary : Screens.Primary;
        if (screen != null)
        {
            Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling);
            MaxHeight = Math.Min(MaxHeight, screen.WorkingArea.Height / screen.Scaling);
        }
        if (anchor is { } position)
            Position = position;
        else
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    internal TrayPanelViewModel ViewModel => (TrayPanelViewModel)DataContext!;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        UpdatePosition(ClientSize);
        MainPanelButton.Focus();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdatePosition(e.NewSize);
    }

    void UpdatePosition(Size size)
    {
        if (anchor is not { } point || size.Width <= 0 || size.Height <= 0 ||
            (Screens.ScreenFromPoint(point) ?? Screens.Primary) is not { } screen)
            return;

        var area = screen.WorkingArea;
        var pixels = PixelSize.FromSize(size, screen.Scaling);
        var gap = (int)Math.Ceiling(6 * screen.Scaling);
        var x = Math.Clamp(point.X - pixels.Width / 2, area.X, Math.Max(area.X, area.Right - pixels.Width));
        var above = point.Y - gap - pixels.Height;
        var below = point.Y + gap;
        var top = above >= area.Y || below + pixels.Height > area.Bottom ? above : below;
        var y = Math.Clamp(top, area.Y, Math.Max(area.Y, area.Bottom - pixels.Height));
        var position = new PixelPoint(x, y);
        if (Position != position)
            Position = position;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss(returnFocus: true);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        (DataContext as TrayPanelViewModel)?.Dispose();
        base.OnClosed(e);
    }

    void Dismiss(bool returnFocus = false)
    {
        if (closed) return;
        Close();
        if (returnFocus)
            restoreTrayFocus?.Invoke();
    }

    void Restore_OnClick(object? sender, RoutedEventArgs e)
    {
        Dismiss();
        App.Instance.RestoreMainWindow();
    }

    void Exit_OnClick(object? sender, RoutedEventArgs e) => App.Instance.Shutdown();
}
