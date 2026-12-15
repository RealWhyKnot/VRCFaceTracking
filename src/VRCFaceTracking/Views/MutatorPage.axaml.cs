using Avalonia;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.DependencyInjection;
using VRCFaceTracking.Contracts;
using VRCFaceTracking.ViewModels;

namespace VRCFaceTracking.Views;

internal sealed partial class MutatorPage : UserControl, INotifyNavigated
{
    public MutatorPage()
        : this(Ioc.Default.GetRequiredService<MutatorViewModel>())
    {
    }

    public MutatorPage(MutatorViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private MutatorViewModel? ViewModel => DataContext as MutatorViewModel;

    public void OnNavigatedTo() => ViewModel?.Start();

    public void OnNavigatedFrom() => ViewModel?.Stop();

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ViewModel?.Stop();
    }
}
