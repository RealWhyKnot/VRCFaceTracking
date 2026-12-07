using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.DependencyInjection;
using VRCFaceTracking.Contracts;
using VRCFaceTracking.Services.Logging;
using VRCFaceTracking.ViewModels;

namespace VRCFaceTracking.Views;

internal sealed partial class OutputPage : UserControl, INotifyNavigated
{
    private static readonly CompositeFormat LogSavedFormat = CompositeFormat.Parse(Strings.Resources.LogSaved);
    private static readonly CompositeFormat LogSaveFailedFormat = CompositeFormat.Parse(Strings.Resources.LogSaveFailed);

    private OutputViewModel ViewModel => (OutputViewModel)DataContext!;
    private const double StickThreshold = 40;
    private bool _snapping;
    private bool _autoScroll = true;
    private bool _attached;

    public OutputPage()
    {
        InitializeComponent();
        DataContext = Ioc.Default.GetRequiredService<OutputViewModel>();

        LogItems.AddHandler(ScrollViewer.ScrollChangedEvent, OnLogItemsScrollChanged, RoutingStrategies.Bubble);
    }

    public void OnNavigatedTo()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        OutputPageLogger.AttachViewer();
    }

    public void OnNavigatedFrom()
    {
        if (!_attached)
        {
            return;
        }

        _attached = false;
        OutputPageLogger.DetachViewer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        OnNavigatedFrom();
    }

    private void OnLogItemsScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (!_autoScroll || _snapping || LogItems.Scroll is not { } scroll)
        {
            return;
        }

        if (e.ExtentDelta.Y <= 0)
        {
            return;
        }

        double prevExtent = scroll.Extent.Height - e.ExtentDelta.Y;
        double prevTarget = prevExtent - scroll.Viewport.Height;
        double prevOffsetY = scroll.Offset.Y - e.OffsetDelta.Y;
        bool wasAtBottom = prevTarget <= 0 || prevTarget - prevOffsetY <= StickThreshold;
        if (!wasAtBottom)
        {
            return;
        }

        double target = scroll.Extent.Height - scroll.Viewport.Height;
        if (target <= 0 || scroll.Offset.Y >= target)
        {
            return;
        }

        _snapping = true;
        try { scroll.Offset = scroll.Offset.WithY(target); }
        finally { _snapping = false; }
    }

    private static string JoinedLogText()
        => string.Join(Environment.NewLine, OutputPageLogger.AllLogs.Select(l => l.Message));

    private async void CopyToClipboard_Click(object? sender, RoutedEventArgs e)
    {
        IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(JoinedLogText());
            ViewModel.StatusMessage = Strings.Resources.CopiedToClipboard;
        }
        catch (Exception ex) when (ex is TimeoutException or COMException)
        {
            ViewModel.StatusMessage = Strings.Resources.OutputActionFailed;
        }
    }

    private async void SaveToFile_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null)
        {
            return;
        }

        IStorageFile? file;
        try
        {
            file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Strings.Resources.SaveLogPickerTitle,
                SuggestedFileName = $"vrcft-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
                FileTypeChoices = [new FilePickerFileType("Text") { Patterns = ["*.txt"] }],
            });
        }
        catch (COMException)
        {
            ViewModel.StatusMessage = Strings.Resources.OutputActionFailed;
            return;
        }

        if (file == null)
        {
            ViewModel.StatusMessage = Strings.Resources.OperationCancelled;
            return;
        }

        string[] lines = SnapshotLogs();

        try
        {
            await using Stream stream = await file.OpenWriteAsync();
            await Task.Run(() => WriteLinesAsync(stream, lines, CancellationToken.None));

            ViewModel.StatusMessage = string.Format(CultureInfo.CurrentCulture, LogSavedFormat, file.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ViewModel.StatusMessage = string.Format(CultureInfo.CurrentCulture, LogSaveFailedFormat, file.Name);
        }
    }

    private static string[] SnapshotLogs()
    {
        string[] lines = new string[OutputPageLogger.AllLogs.Count];
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = OutputPageLogger.AllLogs[i].Message;
        }

        return lines;
    }

    private static async Task WriteLinesAsync(Stream stream, string[] lines, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(stream, leaveOpen: true);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                await writer.WriteAsync(writer.NewLine.AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            await writer.WriteAsync(lines[i].AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private async void OpenLogsFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string dir = Core.Logging.LogDirectories.Current;
            Directory.CreateDirectory(dir);
            ILauncher? launcher = TopLevel.GetTopLevel(this)?.Launcher;
            if (launcher != null)
            {
                await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ViewModel.StatusMessage = Strings.Resources.OutputActionFailed;
        }
    }

    private void ClearLogs_Click(object? sender, RoutedEventArgs e)
        => OutputPageLogger.Clear();

    private void AutoScrollToggle_IsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        _autoScroll = sender is ToggleButton { IsChecked: true };
        if (_autoScroll && LogItems?.Scroll is { } scroll)
        {
            double target = scroll.Extent.Height - scroll.Viewport.Height;
            if (target > 0)
            {
                scroll.Offset = scroll.Offset.WithY(target);
            }
        }
    }
}
