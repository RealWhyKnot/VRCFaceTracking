using VRCFaceTracking.Core.Params.Data.Mutation;

namespace VRCFaceTracking.ViewModels;

internal sealed class EyelidTargetRowViewModel : SettingRowViewModel
{
    private readonly MutationProperty _property;

    public EyelidTargetRowViewModel(TrackingCardViewModel card, MutationProperty property)
        : base(card, property)
    {
        _property = property;
    }

    public int SelectedIndex
    {
        get => _property.BoolValue ? 1 : 0;
        set
        {
            if (value is 0 or 1 && value != SelectedIndex)
            {
                _property.BoolValue = value == 1;
            }
        }
    }

    protected override void OnValueChanged() => OnPropertyChanged(nameof(SelectedIndex));
}
