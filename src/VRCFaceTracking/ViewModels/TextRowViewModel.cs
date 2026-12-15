using System.ComponentModel;
using VRCFaceTracking.Core.Params.Data.Mutation;

namespace VRCFaceTracking.ViewModels;

internal sealed class TextRowViewModel : SettingRowViewModel
{
    private static readonly PropertyChangedEventArgs TextArgs = new(nameof(Text));
    private static readonly PropertyChangedEventArgs NumberArgs = new(nameof(Number));

    private readonly MutationProperty _property;

    public TextRowViewModel(TrackingCardViewModel card, MutationProperty property)
        : base(card, property)
    {
        _property = property;
    }

    public bool IsInteger => _property.Value is int;

    public double Minimum => _property.Min;

    public double Maximum => _property.Max;

    public double Number
    {
        get => _property.FloatValue;
        set => _property.Value = (int)Controls.NumberField.Snap(value, Minimum, Maximum, 1);
    }

    public string Text
    {
        get => _property.StringValue;
        set => _property.StringValue = value ?? string.Empty;
    }

    protected override void OnValueChanged() => OnPropertyChanged(IsInteger ? NumberArgs : TextArgs);
}
