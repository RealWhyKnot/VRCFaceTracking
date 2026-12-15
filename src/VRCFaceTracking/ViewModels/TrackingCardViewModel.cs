using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Params.Data.Mutation;
using VRCFaceTracking.Helpers;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.ViewModels;

internal sealed class TrackingCardViewModel : ObservableObject
{
    private static readonly PropertyChangedEventArgs IsOnArgs = new(nameof(IsOn));
    private static readonly PropertyChangedEventArgs ChipTextArgs = new(nameof(ChipText));
    private static readonly PropertyChangedEventArgs ChipKindArgs = new(nameof(ChipKind));
    private static readonly PropertyChangedEventArgs ProgressArgs = new(nameof(Progress));
    private static readonly PropertyChangedEventArgs ShowProgressArgs = new(nameof(ShowProgress));
    private static readonly PropertyChangedEventArgs IsMoreOpenArgs = new(nameof(IsMoreOpen));
    private static readonly PropertyChangedEventArgs MoreLabelArgs = new(nameof(MoreLabel));
    private static readonly PropertyChangedEventArgs HasMoreArgs = new(nameof(HasMore));
    private static readonly PropertyChangedEventArgs ShowMoreArgs = new(nameof(ShowMore));
    private static readonly PropertyChangedEventArgs CanToggleArgs = new(nameof(CanToggle));
    private static readonly PropertyChangedEventArgs NoteTextArgs = new(nameof(NoteText));
    private static readonly PropertyChangedEventArgs HasNoteArgs = new(nameof(HasNote));
    private static readonly PropertyChangedEventArgs ShowDescriptionArgs = new(nameof(ShowDescription));

    private int _cachedLearningPercent = -1;
    private string? _cachedLearningText;
    private int _cachedChangedCount = -1;
    private string? _cachedChangedText;
    private bool? _expanded;
    private int _cachedOnCount = -1;
    private string? _cachedCountText;
    private AvatarGapReport? _cachedGapReport;
    private string? _cachedGapNote;
    private (CalibrationStatus Status, bool CalibrateEyes)? _cachedCalibrationNoteKey;
    private string? _cachedCalibrationNote;

    public TrackingCardViewModel(MutatorViewModel page, TrackingCard card, IReadOnlyList<TrackingMutation> units)
    {
        Page = page;
        Card = card;
        Units = units;
        string fallbackTitle = units.Count > 0 ? units[0].Name : card.ToString();
        Title = TrackingText.Get($"TrackingCard_{card}_Title", fallbackTitle);
        Description = TrackingText.Get($"TrackingCard_{card}_Description", units.Count == 1 ? units[0].Description : string.Empty);
        SwitchName = TrackingText.Format(Resources.TrackingCard_SwitchName, Title);
        BuildRows();
        SelectedRangeGroup = RangeGroups.Find(group => group.ChangedCount > 0) ?? RangeGroups.FirstOrDefault();
        IsMoreOpen = Rows.Exists(row => row.IsAdvanced && row.IsSelected);
        RefreshStatus(DateTimeOffset.UtcNow);
    }

    public MutatorViewModel Page { get; }

    public TrackingCard Card { get; }

    public IReadOnlyList<TrackingMutation> Units { get; }

    public string Title { get; }

    public string Description { get; }

    public bool HasDescription => Description.Length > 0;

    public bool ShowDescription => HasDescription && !HasNote && (!IsGroup || !IsExpanded);

    public string SwitchName { get; }

    public List<SettingSectionViewModel> RangeGroups { get; } = [];

    public bool HasRangeGroups => RangeGroups.Count > 0;

    public bool ShowMainSections => !HasRangeGroups || RangeGroups.Exists(group => group.ChangedCount > 0);

    public SettingSectionViewModel? SelectedRangeGroup
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(SelectedRangeRows));
            }
        }
    }

    public IReadOnlyList<SettingRowViewModel> SelectedRangeRows => SelectedRangeGroup?.Rows ?? [];

    public List<SettingRowViewModel> Rows { get; } = [];

    public List<ToggleRowViewModel> Toggles { get; } = [];

    public List<SettingSectionViewModel> MainSections { get; } = [];

    public List<SettingSectionViewModel> MoreSections { get; } = [];

    public bool IsGroup => Card is TrackingCard.Eyes or TrackingCard.Mouth or TrackingCard.FillIns or TrackingCard.AutoFixes;

    public bool IsOn
    {
        get
        {
            if (IsGroup)
            {
                return Rows.Exists(row => row.IsSelected);
            }

            for (int i = 0; i < Units.Count; i++)
            {
                if (Units[i].IsCardOn(Card))
                {
                    return true;
                }
            }

            return false;
        }

        set
        {
            if (IsGroup || value == IsOn)
            {
                return;
            }

            foreach (TrackingMutation unit in Units)
            {
                unit.SetCardOn(Card, value);
            }

            Refresh();
        }
    }

    public bool IsExpanded
    {
        get => _expanded ?? IsOn;
        set
        {
            if (SetProperty(ref _expanded, value))
            {
                OnPropertyChanged(nameof(ShowSettings));
                OnPropertyChanged(ShowDescriptionArgs);
                OnPropertyChanged(HasMoreArgs);
                OnPropertyChanged(ShowMoreArgs);
            }
        }
    }

    public bool ShowSettings => IsGroup ? IsExpanded : IsOn;

    public bool ShowChip => IsOn && (IsGroup || Card is TrackingCard.Calibration or TrackingCard.Advanced);

    public void SetChoice(SettingRowViewModel choice, object value)
    {
        if (choice.Unit is not { } unit || choice.Component is not MutationProperty property)
        {
            return;
        }

        IsExpanded = true;
        if (!choice.UnitOn)
        {
            foreach (SettingRowViewModel sibling in Rows)
            {
                if (sibling != choice && sibling.IsChoice && sibling.Unit == unit && sibling.Component is MutationProperty other)
                {
                    other.Value = other.Type == MutationPropertyType.CheckBox ? false : 0f;
                }
            }
        }

        property.Value = value;
        bool enabled = Rows.Exists(row => row.Unit == unit && row.HasSelection);
        if (choice.UnitOn != enabled)
        {
            unit.SetCardOn(Card, enabled);
        }

        Refresh();
    }

    public bool CanToggle => Page.MasterOn;

    public string NoteText { get; private set; } = string.Empty;

    public bool HasNote => NoteText.Length > 0;

    public string ChipText { get; private set; } = string.Empty;

    public ChipKind ChipKind { get; private set; }

    public double Progress { get; private set; }

    public bool ShowProgress { get; private set; }

    public bool HasMore => ShowSettings && MoreSections.Exists(section => section.IsVisible);

    public bool ShowMore => HasMore && IsMoreOpen;

    public bool IsMoreOpen
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged(IsMoreOpenArgs);
            OnPropertyChanged(MoreLabelArgs);
            OnPropertyChanged(ShowMoreArgs);
        }
    }

    public string MoreLabel => IsMoreOpen ? Resources.TrackingCard_Fewer : Resources.TrackingCard_More;

    public void Refresh()
    {
        OnPropertyChanged(IsOnArgs);
        OnPropertyChanged(nameof(IsExpanded));
        OnPropertyChanged(nameof(ShowSettings));
        OnPropertyChanged(nameof(ShowChip));
        OnPropertyChanged(ShowDescriptionArgs);
        OnPropertyChanged(CanToggleArgs);
        foreach (SettingRowViewModel row in Rows)
        {
            row.Refresh();
        }

        RefreshVisibility();
        RefreshStatus(DateTimeOffset.UtcNow);
    }

    public void Detach()
    {
        foreach (SettingRowViewModel row in Rows)
        {
            row.Detach();
        }
    }

    public void RefreshVisibility()
    {
        foreach (SettingSectionViewModel section in MainSections)
        {
            section.Refresh();
        }

        foreach (SettingSectionViewModel section in MoreSections)
        {
            section.Refresh();
        }

        OnPropertyChanged(HasMoreArgs);
        OnPropertyChanged(ShowMoreArgs);
    }

    public void RefreshRanges()
    {
        OnPropertyChanged(nameof(ShowMainSections));
        RefreshStatus();
    }

    public void RefreshStatus() => RefreshStatus(DateTimeOffset.UtcNow);

    public void RefreshStatus(DateTimeOffset now)
    {
        foreach (ToggleRowViewModel toggle in Toggles)
        {
            toggle.RefreshState(now);
        }

        (string text, ChipKind kind, double progress, bool showProgress) = ComputeChip();
        if (!string.Equals(text, ChipText, StringComparison.Ordinal))
        {
            ChipText = text;
            OnPropertyChanged(ChipTextArgs);
        }

        if (kind != ChipKind)
        {
            ChipKind = kind;
            OnPropertyChanged(ChipKindArgs);
        }

        if (Math.Abs(progress - Progress) > 0.001)
        {
            Progress = progress;
            OnPropertyChanged(ProgressArgs);
        }

        if (showProgress != ShowProgress)
        {
            ShowProgress = showProgress;
            OnPropertyChanged(ShowProgressArgs);
        }

        RefreshNote();
    }

    private void RefreshNote()
    {
        string noteText = IsOn ? ComputeNoteText() ?? string.Empty : string.Empty;
        if (string.Equals(noteText, NoteText, StringComparison.Ordinal))
        {
            return;
        }

        bool hadNote = HasNote;
        NoteText = noteText;
        OnPropertyChanged(NoteTextArgs);
        if (hadNote != HasNote)
        {
            OnPropertyChanged(HasNoteArgs);
            OnPropertyChanged(ShowDescriptionArgs);
        }
    }

    private string? ComputeNoteText()
    {
        if (Card == TrackingCard.FillIns)
        {
            AvatarGapReport? report = Page.GapReport;
            if (!ReferenceEquals(report, _cachedGapReport))
            {
                _cachedGapReport = report;
                _cachedGapNote = AvatarGapText.Describe(report);
            }

            return _cachedGapNote;
        }

        if (Card == TrackingCard.Calibration && FindCalibration() is { } calibration)
        {
            (CalibrationStatus Status, bool CalibrateEyes) key = (calibration.Status, calibration.CalibrateEyes);
            if (_cachedCalibrationNoteKey != key)
            {
                _cachedCalibrationNoteKey = key;
                _cachedCalibrationNote = CalibrationHealthText.Describe(calibration.Status, calibration.CalibrateEyes);
            }

            return _cachedCalibrationNote;
        }

        return null;
    }

    private Calibration? FindCalibration()
    {
        foreach (TrackingMutation unit in Units)
        {
            if (unit is Calibration calibration)
            {
                return calibration;
            }
        }

        return null;
    }

    private (string Text, ChipKind Kind, double Progress, bool ShowProgress) ComputeChip()
    {
        if (!IsOn)
        {
            return (Resources.TrackingChip_Off, ChipKind.Neutral, 0, false);
        }

        if (!Page.MasterOn)
        {
            return (Resources.TrackingChip_Paused, ChipKind.Neutral, 0, false);
        }

        foreach (TrackingMutation unit in Units)
        {
            if (unit is Calibration calibration && Card == TrackingCard.Calibration)
            {
                return CalibrationChip(calibration.Status);
            }

            if (unit is SignalFillIn fill && Card == TrackingCard.FillIns)
            {
                return FillChip(fill.FillState);
            }
        }

        return Card == TrackingCard.Advanced ? RangeChip() : CountChip();
    }

    private (string Text, ChipKind Kind, double Progress, bool ShowProgress) CalibrationChip(CalibrationStatus status)
    {
        if (status.State == CalibrationState.Learning)
        {
            int percent = (int)Math.Floor(status.Progress * 100);
            if (_cachedLearningPercent != percent || _cachedLearningText is null)
            {
                _cachedLearningPercent = percent;
                _cachedLearningText = TrackingText.Format(Resources.TrackingChip_Learning, percent.ToString(CultureInfo.CurrentCulture));
            }

            return (_cachedLearningText, ChipKind.Progress, status.Progress, status.Progress > 0);
        }

        return status.State == CalibrationState.Ready
            ? (Resources.TrackingChip_Ready, ChipKind.Success, 1, false)
            : (Resources.TrackingChip_Off, ChipKind.Neutral, 0, false);
    }

    private (string Text, ChipKind Kind, double Progress, bool ShowProgress) FillChip(FillInState state) => state switch
    {
        FillInState.WaitingForAvatar => (Resources.TrackingChip_WaitingForAvatar, ChipKind.Neutral, 0, false),
        FillInState.NativeFaceTracking => (Resources.TrackingChip_PausedForVrChat, ChipKind.Neutral, 0, false),
        FillInState.NotNeeded => (Resources.TrackingChip_NotNeeded, ChipKind.Neutral, 0, false),
        FillInState.Filling when Toggles.Exists(toggle => toggle.IsStateActive) => (Resources.TrackingChip_Filling, ChipKind.Success, 0, false),
        FillInState.Filling => (Resources.TrackingChip_Ready, ChipKind.Neutral, 0, false),
        FillInState.Off => (Resources.TrackingChip_Off, ChipKind.Neutral, 0, false),
        _ => (Resources.TrackingChip_Off, ChipKind.Neutral, 0, false),
    };

    private (string Text, ChipKind Kind, double Progress, bool ShowProgress) RangeChip()
    {
        int changed = 0;
        foreach (SettingRowViewModel row in Rows)
        {
            if (row is RangeRowViewModel { IsDefault: false })
            {
                changed++;
            }
        }

        if (changed == 0)
        {
            return (Resources.TrackingChip_DefaultRanges, ChipKind.Neutral, 0, false);
        }

        if (_cachedChangedCount != changed || _cachedChangedText is null)
        {
            _cachedChangedCount = changed;
            _cachedChangedText = TrackingText.Format(Resources.TrackingChip_Changed, changed);
        }

        return (_cachedChangedText, ChipKind.Success, 0, false);
    }

    private (string Text, ChipKind Kind, double Progress, bool ShowProgress) CountChip()
    {
        if (!IsGroup)
        {
            return (Resources.TrackingChip_On, ChipKind.Success, 0, false);
        }

        int on = 0;
        foreach (SettingRowViewModel row in Rows)
        {
            if (row.IsSelected)
            {
                on++;
            }
        }

        if (_cachedOnCount != on || _cachedCountText is null)
        {
            _cachedOnCount = on;
            _cachedCountText = TrackingText.Format(Resources.TrackingChip_Count, on);
        }

        return (_cachedCountText, ChipKind.Success, 0, false);
    }

    private void BuildRows()
    {
        foreach ((SettingRowViewModel row, string? group) in CollectRows())
        {
            Rows.Add(row);
            if (row is ToggleRowViewModel toggle)
            {
                Toggles.Add(toggle);
            }

            List<SettingSectionViewModel> area = row is RangeRowViewModel && Card == TrackingCard.Advanced
                ? RangeGroups
                : row.IsAdvanced ? MoreSections : MainSections;
            string key = group ?? string.Empty;
            SettingSectionViewModel? section = area.Find(candidate => string.Equals(candidate.Key, key, StringComparison.Ordinal));
            if (section == null)
            {
                bool titled = Card is TrackingCard.Advanced or TrackingCard.Other || (Card == TrackingCard.Eyes && group is "Gaze");
                string? title = titled && group != null ? SectionTitle(group) : null;
                section = new SettingSectionViewModel(key, title);
                area.Add(section);
            }

            section.Rows.Add(row);
            row.Section = section;
        }

        foreach (SettingRowViewModel row in Rows)
        {
            if (row.DependsOn is { } parentKey)
            {
                row.Parent = Toggles.Find(toggle => ReferenceEquals(toggle.Unit, row.Unit) && string.Equals(toggle.Metadata?.Key, parentKey, StringComparison.Ordinal));
            }
        }
    }

    private List<(SettingRowViewModel Row, string? Group)> CollectRows()
    {
        List<(SettingRowViewModel Row, int Order, int UnitOrder, int UnitIndex, int Index, string? Group)> found = [];
        for (int unitIndex = 0; unitIndex < Units.Count; unitIndex++)
        {
            TrackingMutation unit = Units[unitIndex];
            foreach (IMutationComponent component in unit.Components)
            {
                TrackingCard home = component.Metadata?.Card ?? unit.HomeCard;
                if (home == Card && Create(component) is { } row)
                {
                    string? group = Card == TrackingCard.Other ? unit.Name : component.Group;
                    found.Add((row, component.Metadata?.Order ?? 0, unit.CardOrder, unitIndex, component.Metadata?.Index ?? 0, group));
                }
            }
        }

        found.Sort((a, b) =>
        {
            int result = a.Order.CompareTo(b.Order);
            if (result == 0)
            {
                result = a.UnitOrder.CompareTo(b.UnitOrder);
            }

            if (result == 0)
            {
                result = a.UnitIndex.CompareTo(b.UnitIndex);
            }

            return result == 0 ? a.Index.CompareTo(b.Index) : result;
        });

        return found.ConvertAll(item => (item.Row, item.Group));
    }

    private string SectionTitle(string group) =>
        Card == TrackingCard.Other
            ? group
            : TrackingText.Get("TrackingSection_" + group.Replace(' ', '_'), group);

    private SettingRowViewModel? Create(IMutationComponent component) => component switch
    {
        MutationRangeProperty range => new RangeRowViewModel(this, range),
        MutationAction action => new ActionRowViewModel(this, action),
        MutationProperty { Metadata: { Owner: EyeAssists, Key: nameof(EyeAssists.SyncToMostOpen) } } target => new EyelidTargetRowViewModel(this, target),
        MutationProperty { Type: MutationPropertyType.CheckBox } toggle => new ToggleRowViewModel(this, toggle),
        MutationProperty { Type: MutationPropertyType.Slider } slider => new SliderRowViewModel(this, slider),
        MutationProperty text => new TextRowViewModel(this, text),
        _ => null,
    };
}
