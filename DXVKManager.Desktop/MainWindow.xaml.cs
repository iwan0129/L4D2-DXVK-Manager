using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DXVKManager.Desktop.Components;
using DXVKManager.Desktop.Services;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace DXVKManager.Desktop;

/// <summary>Hosts the Blazor interface inside the borderless WPF chrome.</summary>
public partial class MainWindow : Window
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmSizing = 0x0214;
    private const int WmExitSizeMove = 0x0232;
    private const uint MonitorDefaultToNearest = 0x00000002;

    // Must match the Width/Height attributes in MainWindow.xaml.
    private const double InitialWidthDips = 940;
    private const double InitialHeightDips = 640;

    private bool isResizingWindow;
    private WindowBounds normalBounds = new() { Width = InitialWidthDips, Height = InitialHeightDips };
    private readonly BlazorWebView blazorWebView;
    private readonly SettingsService settings;
    private HwndSource? windowSource;

    public MainWindow(IServiceProvider services, SettingsService settings)
    {
        InitializeComponent();

        // The window first renders maximized (see OnSourceInitialized) before OnContentRendered
        // restores the saved geometry; keeping it transparent until then hides that flash.
        Opacity = 0;

        this.settings = settings;

        blazorWebView = new PatcherBlazorWebView
        {
            HostPage = "wwwroot\\index.html",
            Services = services,
        };
        blazorWebView.RootComponents.Add<Home>("#app");
        blazorWebView.BlazorWebViewInitializing += (_, args) =>
            args.UserDataFolder = Path.Combine(SettingsService.DataDirectory, "WebView2");

        webViewHost.Child = blazorWebView;
    }

    private sealed class PatcherBlazorWebView : BlazorWebView
    {
        public override IFileProvider CreateFileProvider(string contentRootDir)
        {
            string? applicationDirectory = Path.GetDirectoryName(Environment.ProcessPath);
            string contentRoot = applicationDirectory is null
                ? contentRootDir
                : Path.Combine(applicationDirectory, "wwwroot");
            return base.CreateFileProvider(contentRoot);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        windowSource = (HwndSource)PresentationSource.FromVisual(this)!;
        windowSource.AddHook(WindowProc);

        // The borderless window must not be laid out in the Normal state before the WebView2 host
        // exists: WPF then hands it the monitor work-area size and the window grows on its own.
        // Maximizing first lets the shell own the size; ContentRendered takes it back down to the
        // designed size once the content has been laid out.
        WindowState = WindowState.Maximized;

        // Dragging or resizing never raises StateChanged, so the geometry has to be tracked here
        // too or a moved window would save its stale pre-restore position.
        LocationChanged += OnWindowGeometryChanged;
        SizeChanged += OnWindowGeometryChanged;
    }

    // Restores the geometry saved at the last close; with nothing saved the window comes up at its
    // designed size, centered on the monitor's work area.
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);

        WindowBounds? saved = settings.Current.Bounds;
        // A saved 0,0 position is the stale default the old tracking could persist, not a real
        // placement, so it falls through to the centered restore instead of pinning the window
        // to the screen corner.
        if (saved is not null && saved.Width > 0 && saved.Height > 0 && !(saved.Left == 0 && saved.Top == 0))
        {
            Width = saved.Width;
            Height = saved.Height;
            Left = saved.Left;
            Top = saved.Top;
            normalBounds = new WindowBounds { Left = saved.Left, Top = saved.Top, Width = saved.Width, Height = saved.Height };
            WindowState = saved.Maximized ? WindowState.Maximized : WindowState.Normal;
            Opacity = 1;
            return;
        }

        Width = InitialWidthDips;
        Height = InitialHeightDips;

        IntPtr monitor = MonitorFromWindow(windowSource?.Handle ?? IntPtr.Zero, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            WindowState = WindowState.Normal;
            Opacity = 1;
            return;
        }

        MonitorInfo monitorInfo = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
        {
            WindowState = WindowState.Normal;
            Opacity = 1;
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double width = Width * dpi.DpiScaleX;
        double height = Height * dpi.DpiScaleY;
        Left = (monitorInfo.Work.Left + (monitorInfo.Work.Right - monitorInfo.Work.Left - width) / 2) / dpi.DpiScaleX;
        Top = (monitorInfo.Work.Top + (monitorInfo.Work.Bottom - monitorInfo.Work.Top - height) / 2) / dpi.DpiScaleY;
        normalBounds = new WindowBounds { Left = Left, Top = Top, Width = Width, Height = Height };
        WindowState = WindowState.Normal;
        Opacity = 1;
    }

    protected override void OnClosed(EventArgs e)
    {
        // A maximized window reports the monitor rect as its size, so the pre-maximize geometry is
        // what has to be remembered for the restore.
        settings.SetWindowBounds(new WindowBounds
        {
            Left = normalBounds.Left,
            Top = normalBounds.Top,
            Width = normalBounds.Width,
            Height = normalBounds.Height,
            Maximized = WindowState == WindowState.Maximized,
        });

        base.OnClosed(e);
    }

    // Borderless maximized WPF windows otherwise size to the monitor, covering its taskbar.
    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WebView2 does not redraw cleanly frame by frame while the window is being resized, so
        // it is swapped for a plain placeholder until the resize finishes.
        if (message == WmSizing && !isResizingWindow)
        {
            isResizingWindow = true;
            webViewHost.Visibility = Visibility.Hidden;
            resizePlaceholder.Visibility = Visibility.Visible;
            return IntPtr.Zero;
        }

        if (message == WmExitSizeMove && isResizingWindow)
        {
            isResizingWindow = false;
            resizePlaceholder.Visibility = Visibility.Collapsed;
            webViewHost.Visibility = Visibility.Visible;
            return IntPtr.Zero;
        }

        if (message != WmGetMinMaxInfo)
        {
            return IntPtr.Zero;
        }

        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        MonitorInfo monitorInfo = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
        {
            return IntPtr.Zero;
        }

        MinMaxInfo minMaxInfo = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        minMaxInfo.MaxPosition.X = monitorInfo.Work.Left - monitorInfo.Monitor.Left;
        minMaxInfo.MaxPosition.Y = monitorInfo.Work.Top - monitorInfo.Monitor.Top;
        minMaxInfo.MaxSize.X = monitorInfo.Work.Right - monitorInfo.Work.Left;
        minMaxInfo.MaxSize.Y = monitorInfo.Work.Bottom - monitorInfo.Work.Top;

        // Claiming WM_GETMINMAXINFO drops WPF's own minimum track size, so MinWidth/MinHeight have
        // to be applied here. Without it the window can be dragged below its minimum: the WebView2
        // child HWND keeps the size laid out for the minimum, covers the WindowChrome resize band,
        // and stops answering the edge hit tests, which makes edge resizing impossible.
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        minMaxInfo.MinTrackSize.X = (int)Math.Ceiling(MinWidth * dpi.DpiScaleX);
        minMaxInfo.MinTrackSize.Y = (int)Math.Ceiling(MinHeight * dpi.DpiScaleY);
        Marshal.StructureToPtr(minMaxInfo, lParam, fDeleteOld: false);
        handled = true;
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo monitorInfo);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    private void OnWindowGeometryChanged(object? sender, EventArgs e)
    {
        // Dragging and resizing change the geometry without a state change; remember it so the
        // position saved at close is the one the user actually left the window at.
        if (WindowState == WindowState.Normal)
        {
            normalBounds = new WindowBounds { Left = Left, Top = Top, Width = Width, Height = Height };
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        // A maximized window reports the monitor rect as its size, so only the non-maximized
        // geometry is worth remembering for the next start.
        if (WindowState == WindowState.Normal)
        {
            normalBounds = new WindowBounds
            {
                Left = Left,
                Top = Top,
                Width = Width,
                Height = Height,
            };
        }

        UpdateWindowControlGlyphs();
    }

    private void UpdateWindowControlGlyphs()
    {
        bool isMaximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Visibility = isMaximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = isMaximized ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void ToggleMaximizeWindow_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

}
