using CloudGI.Host.Core.Configuration;
using CloudGI.Host.Core.Games;
using CloudGI.Host.Core.Streaming;
using CloudGI.Host.ViewModels;
using Microsoft.UI.Windowing;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using Windows.UI.ViewManagement;

namespace CloudGI.Host.Views;

public sealed partial class MainWindow : Window
{
    private const double CollapsedNavigationWidth = 48;
    private const double ExpandedNavigationWidth = 192;
    private readonly UISettings _uiSettings = new();
    private Storyboard? _navigationAnimation;
    private bool _isNavigationExpanded;
    private readonly HomePage _homePage;
    private readonly SettingsPage _settingsPage;
    private bool _initialized;
    private readonly StreamingViewModel _streaming;
    private readonly CancellationTokenSource _monitoringCts = new();

    public MainWindow(IGameSettingsStore settingsStore, GameLaunchValidator validator, IGameLaunchService launchService,
        IGameStatusService statusService, ISunshineService sunshine)
    {
        InitializeComponent();
        NavigationRail.Width = CollapsedNavigationWidth;
        Closed += (_, _) =>
        {
            _navigationAnimation?.Stop();
            _monitoringCts.Cancel();
            sunshine.Dispose();
            _monitoringCts.Dispose();
        };
        _streaming = new StreamingViewModel(sunshine);
        _homePage = new HomePage(new MainViewModel(settingsStore, validator, launchService, statusService), _streaming);
        _settingsPage = new SettingsPage(new SettingsViewModel(settingsStore, validator), AppWindow.Id, _streaming);
        _homePage.SettingsRequested += (_, _) => ShowSettings();
        ContentFrame.Content = _homePage;

        // AppWindow uses physical pixels; size the initial window in logical pixels.
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        if (scale <= 0) scale = 1;
        var width = (int)Math.Round(1000 * scale);
        var height = (int)Math.Round(760 * scale);
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        if (display is not null)
        {
            var area = display.WorkArea;
            width = Math.Min(width, area.Width);
            height = Math.Min(height, area.Height);
            AppWindow.Resize(new SizeInt32(width, height));
            AppWindow.Move(new PointInt32(
                area.X + Math.Max(0, (area.Width - width) / 2),
                area.Y + Math.Max(0, (area.Height - height) / 2)));
        }
        else AppWindow.Resize(new SizeInt32(width, height));
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        var token = _monitoringCts.Token;
        var streaming = _streaming.MonitorAsync(token);
        var monitoring = _homePage.ViewModel.MonitorGameStatusAsync(token);
        await _settingsPage.ViewModel.LoadAsync();
        await _homePage.ViewModel.RefreshAsync();
        await Task.WhenAll(monitoring, streaming);
    }

    private void NavigationToggle_Click(object sender, RoutedEventArgs e)
    {
        var expand = _isNavigationExpanded = !_isNavigationExpanded;
        AutomationProperties.SetName(NavigationToggle, expand ? "收起导航菜单" : "展开导航菜单");
        var startWidth = NavigationRail.ActualWidth;
        var startLabelOpacity = HomeNavigationLabel.Opacity;
        _navigationAnimation?.Stop();

        var width = expand ? ExpandedNavigationWidth : CollapsedNavigationWidth;
        var labelOpacity = expand ? 1d : 0d;
        NavigationRail.Width = width;
        HomeNavigationLabel.Opacity = labelOpacity;
        SettingsNavigationLabel.Opacity = labelOpacity;

        if (!_uiSettings.AnimationsEnabled) return;

        // Both columns use the animated rail width, so the page moves with the rail on every frame.
        var storyboard = new Storyboard { FillBehavior = FillBehavior.Stop };
        AddNavigationAnimation(storyboard, NavigationRail, nameof(FrameworkElement.Width), startWidth, width,
            affectsLayout: true);
        AddNavigationAnimation(storyboard, HomeNavigationLabel, nameof(UIElement.Opacity), startLabelOpacity, labelOpacity);
        AddNavigationAnimation(storyboard, SettingsNavigationLabel, nameof(UIElement.Opacity), startLabelOpacity, labelOpacity);
        _navigationAnimation = storyboard;
        storyboard.Begin();
    }

    private static void AddNavigationAnimation(Storyboard storyboard, FrameworkElement target, string property,
        double from, double to, bool affectsLayout = false)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(220)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            EnableDependentAnimation = affectsLayout,
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }

    private async void HomeNavigation_Click(object sender, RoutedEventArgs e)
    {
        HomeNavigation.IsChecked = true;
        SettingsNavigation.IsChecked = false;
        if (ReferenceEquals(ContentFrame.Content, _homePage)) return;
        ContentFrame.Content = _homePage;
        await _homePage.ViewModel.RefreshAsync();
    }

    private void SettingsNavigation_Click(object sender, RoutedEventArgs e) => ShowSettings();

    private void ShowSettings()
    {
        HomeNavigation.IsChecked = false;
        SettingsNavigation.IsChecked = true;
        ContentFrame.Content = _settingsPage;
    }
}
