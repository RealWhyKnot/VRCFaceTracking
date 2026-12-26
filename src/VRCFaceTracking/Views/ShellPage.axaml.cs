using Avalonia;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;
using VRCFaceTracking.Contracts;

namespace VRCFaceTracking.Views;

internal sealed partial class ShellPage : UserControl
{
    private readonly MainPage _mainPage = new();
    private OutputPage? _outputPage;
    private ModuleRegistryPage? _moduleRegistryPage;
    private MutatorPage? _mutatorPage;
    private SettingsPage? _settingsPage;

    private Control? _currentPage;
    private Window? _hostWindow;
    private bool _isPaused;

    public ShellPage()
    {
        InitializeComponent();

        if (!App.EnableMotion)
        {
            PageHost.PageTransition = null;
        }

        NavView.SelectedItem = NavView.MenuItems[0];
        ShowPage(_mainPage);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (TopLevel.GetTopLevel(this) is Window window)
        {
            _hostWindow = window;
            _hostWindow.PropertyChanged += OnWindowPropertyChanged;
            UpdatePauseState(window.WindowState == WindowState.Minimized);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        _hostWindow?.PropertyChanged -= OnWindowPropertyChanged;
        _hostWindow = null;

        UpdatePauseState(paused: true);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty && sender is Window window)
        {
            UpdatePauseState(window.WindowState == WindowState.Minimized);
        }
    }

    private void UpdatePauseState(bool paused)
    {
        if (_isPaused == paused)
        {
            return;
        }

        _isPaused = paused;
        if (_currentPage is INotifyNavigated current)
        {
            if (paused)
            {
                current.OnNavigatedFrom();
            }
            else
            {
                current.OnNavigatedTo();
            }
        }
    }

    private void ShowPage(Control page)
    {
        if (ReferenceEquals(_currentPage, page))
        {
            return;
        }

        if (!_isPaused && _currentPage is INotifyNavigated leaving)
        {
            leaving.OnNavigatedFrom();
        }

        _currentPage = page;
        PageHost.Content = page;

        if (!_isPaused && page is INotifyNavigated notifyNavigated)
        {
            notifyNavigated.OnNavigatedTo();
        }
    }

    private void OnNavigationSelectionChanged(object? sender, FANavigationViewSelectionChangedEventArgs e)
    {
        if (e.IsSettingsSelected)
        {
            ShowPage(_settingsPage ??= new());
            return;
        }

        if (e.SelectedItem is FANavigationViewItem { Tag: string tag })
        {
            ShowPage(tag switch
            {
                "Main" => _mainPage,
                "Output" => _outputPage ??= new(),
                "ModuleRegistry" => _moduleRegistryPage ??= new(),
                "Mutator" => _mutatorPage ??= new(),
                _ => _mainPage,
            });
        }
    }
}
