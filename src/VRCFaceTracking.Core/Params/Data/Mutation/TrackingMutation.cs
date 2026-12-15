using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Contracts.Services;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

public abstract class TrackingMutation
{
    public abstract string Name { get; }

    [JsonIgnore]
    public abstract string Description { get; }

    public abstract MutationPriority Priority { get; }

    [JsonIgnore]
    public virtual int Order => 0;

    [JsonIgnore]
    public virtual int PageOrder => int.MaxValue;

    [JsonIgnore]
    public ObservableCollection<IMutationComponent> Components { get; private set; } = [];

    public virtual bool IsActive { get; set; }

    private long _lastTriggeredTicks;
    private bool _processing;

    [JsonIgnore]
    public virtual string StatusSummary => IsActive ? "Active" : "Off";

    [JsonIgnore]
    public DateTimeOffset? LastTriggeredUtc
    {
        get
        {
            long ticks = Interlocked.Read(ref _lastTriggeredTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    [JsonIgnore]
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    protected void MarkTriggered() => Interlocked.Exchange(ref _lastTriggeredTicks, Clock.GetUtcNow().UtcTicks);

    private readonly long[] _featureTicks = new long[MaxFeatures];

    private const int MaxFeatures = 8;

    protected void MarkTriggered(int feature)
    {
        long now = Clock.GetUtcNow().UtcTicks;
        Interlocked.Exchange(ref _lastTriggeredTicks, now);
        if (feature is >= 0 and < MaxFeatures)
        {
            Interlocked.Exchange(ref _featureTicks[feature], now);
        }
    }

    protected virtual int FeatureOf(string propertyName) => -1;

    public bool ReportsTriggers(string propertyName) => FeatureOf(propertyName) is >= 0 and < MaxFeatures;

    public DateTimeOffset? LastTriggeredFor(string propertyName)
    {
        int feature = FeatureOf(propertyName);
        if (feature is < 0 or >= MaxFeatures)
        {
            return null;
        }

        long ticks = Interlocked.Read(ref _featureTicks[feature]);
        return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
    }

    [JsonIgnore]
    public TrackingCard HomeCard => MutationComponentFactory.ResolveCard(GetType(), TrackingCard.None);

    [JsonIgnore]
    public int CardOrder => GetType().GetCustomAttribute<MutationCardAttribute>()?.Order ?? PageOrder;

    public virtual bool IsCardOn(TrackingCard card) => IsActive;

    public virtual void SetCardOn(TrackingCard card, bool enabled) => ActiveSwitch = enabled;

    [JsonIgnore]
    public bool ActiveSwitch
    {
        get => IsActive;
        set
        {
            if (IsActive == value)
            {
                return;
            }

            IsActive = value;
            _ = SaveAsync(CancellationToken.None);
        }
    }

    [JsonIgnore]
    public ILogger Logger { get; set; } = NullLogger.Instance;

    [JsonIgnore]
    public ILocalSettingsService? LocalSettingsService { get; set; }

    public static TrackingMutation[] GetImplementingMutations(bool ordered = true)
    {
        IEnumerable<TrackingMutation> mutations = Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(type => type.IsSubclassOf(typeof(TrackingMutation)))
            .Select(type => (TrackingMutation)Activator.CreateInstance(type)!);

        if (ordered)
        {
            mutations = mutations.OrderBy(m => m.Priority).ThenBy(m => m.Order).ThenBy(m => m.Name, StringComparer.Ordinal);
        }

        return [.. mutations];
    }

    public virtual void Initialize(UnifiedTrackingData data)
    {
    }

    internal void ProcessFrame(ref UnifiedTrackingData data, bool enabled)
    {
        if (enabled && IsActive)
        {
            _processing = true;
            MutateData(ref data);
        }
        else if (_processing)
        {
            _processing = false;
            Initialize(data);
        }
    }

    public abstract void MutateData(ref UnifiedTrackingData data);

    public void CreateProperties() => Components = MutationComponentFactory.CreateComponents(this);

    public Task SaveAsync(CancellationToken cancellationToken) =>
        LocalSettingsService?.SaveSettingAsync(Name, this, forceLocal: true, cancellationToken) ?? Task.CompletedTask;

    public string DescribeSettings()
    {
        IEnumerable<string> settings = GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Where(property => property.GetCustomAttribute<MutationPropertyAttribute>() is not null)
            .Select(property => $"{property.Name}={FormatSetting(property.GetValue(this))}");
        return $"active={IsActive} {string.Join(' ', settings)}";
    }

    private static string FormatSetting(object? value) => value switch
    {
        null => "null",
        ValueTuple<float, float> range => string.Create(CultureInfo.InvariantCulture, $"{range.Item1}..{range.Item2}"),
        IFormattable formattable => formattable.ToString(format: null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
