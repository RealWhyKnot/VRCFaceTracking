using CommunityToolkit.Mvvm.ComponentModel;
using VRCFaceTracking.Helpers;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.ViewModels;

internal sealed class SettingSectionViewModel : ObservableObject
{
    public SettingSectionViewModel(string key, string? title)
    {
        Key = key;
        Title = title ?? string.Empty;
    }

    public string Key { get; }

    public string Title { get; }

    public bool ShowTitle => Title.Length > 0;

    public List<SettingRowViewModel> Rows { get; } = [];

    public bool IsVisible => Rows.Exists(row => row.IsVisible);

    public int ChangedCount => Rows.Count(row => row is RangeRowViewModel { IsDefault: false });

    public string RangeTitle => ChangedCount is > 0 and var count ? TrackingText.Format(Resources.TrackingRange_GroupChanged, Title, count) : Title;

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(RangeTitle));
    }
}
