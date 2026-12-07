using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCFaceTracking.Core.Library;
using VRCFaceTracking.Core.Types;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.ViewModels;

internal sealed partial class CameraStreamsViewModel : ObservableObject
{
    private static readonly PropertyChangedEventArgs HasCamerasArgs = new(nameof(HasCameras));

    private readonly Func<Guid, CameraControlCommand, bool> _send;
    private readonly TimeProvider _time;
    private readonly CameraStreamViewModel.Decoding? _decoding;
    private readonly bool _pauseWhenBlurred;
    private readonly bool _asyncRaw;
    private readonly Dictionary<(Guid ModuleId, string StreamId), long> _expired = [];
    private readonly HashSet<(Guid ModuleId, string StreamId)> _live = [];
    private readonly List<(Guid ModuleId, string StreamId)> _expiredToRemove = [];
    private readonly List<CameraStreamSnapshot> _snapshots = [];
    private int _version;
    private bool _hasVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlurButtonText))]
    private bool _isBlurred = true;

    [ObservableProperty] private bool _showGuides;

    [ObservableProperty] private bool _isFrozen;

    public CameraStreamsViewModel(
        Func<Guid, CameraControlCommand, bool>? send = null,
        TimeProvider? time = null,
        CameraStreamViewModel.Decoding? decoding = null,
        bool pauseWhenBlurred = false,
        bool asyncRaw = false)
    {
        _send = send ?? ((_, _) => false);
        _time = time ?? TimeProvider.System;
        _decoding = decoding;
        _pauseWhenBlurred = pauseWhenBlurred;
        _asyncRaw = asyncRaw;
    }

    public ObservableCollection<CameraStreamViewModel> Streams { get; } = [];

    public bool HasCameras => Streams.Count > 0;

    public string BlurButtonText => IsBlurred ? Resources.Camera_Show : Resources.Camera_Blur;

    public void Refresh(CameraStreamRegistry registry)
    {
        int version = registry.Version;
        if (_hasVersion && version == _version)
        {
            Tick();
            return;
        }

        registry.Snapshot(_snapshots);
        Apply(_snapshots);
        _version = version;
        _hasVersion = true;
    }

    public void Refresh(IReadOnlyList<CameraStreamSnapshot> snapshots)
    {
        _hasVersion = false;
        Apply(snapshots);
    }

    public void Reset()
    {
        IsBlurred = true;
        IsFrozen = false;
        foreach (CameraStreamViewModel stream in Streams)
        {
            stream.Clear();
        }

        Streams.Clear();
        _expired.Clear();
        _live.Clear();
        _snapshots.Clear();
        _hasVersion = false;
        OnPropertyChanged(HasCamerasArgs);
    }

    partial void OnIsBlurredChanged(bool value)
    {
        foreach (CameraStreamViewModel stream in Streams)
        {
            stream.IsBlurred = value;
        }
    }

    partial void OnShowGuidesChanged(bool value)
    {
        foreach (CameraStreamViewModel stream in Streams)
        {
            stream.ShowGuides = value;
        }
    }

    private void Apply(IReadOnlyList<CameraStreamSnapshot> snapshots)
    {
        bool had = HasCameras;
        _live.Clear();
        int count = Math.Min(snapshots.Count, CameraStreamRegistry.MaxStreams);
        for (int i = 0; i < count; i++)
        {
            CameraStreamSnapshot snapshot = snapshots[i];
            (Guid ModuleId, string StreamId) key = (snapshot.ModuleId, snapshot.StreamId);
            _live.Add(key);
            if (_expired.TryGetValue(key, out long dead) && snapshot.Sequence <= dead)
            {
                continue;
            }

            CameraStreamViewModel? stream = FindStream(snapshot);
            if (stream == null)
            {
                if (Streams.Count >= CameraStreamRegistry.MaxStreams)
                {
                    continue;
                }

                stream = new CameraStreamViewModel(snapshot, _send, _time, _decoding, _pauseWhenBlurred, _asyncRaw)
                {
                    IsBlurred = IsBlurred,
                    ShowGuides = ShowGuides,
                };
                Streams.Add(stream);
            }

            if (!stream.Update(snapshot, IsFrozen))
            {
                _expired[key] = Math.Max(snapshot.Sequence, stream.LastSequence);
                Streams.Remove(stream);
            }
        }

        RemoveMissing();
        if (had != HasCameras)
        {
            OnPropertyChanged(HasCamerasArgs);
        }
    }

    private CameraStreamViewModel? FindStream(CameraStreamSnapshot snapshot)
    {
        for (int i = 0; i < Streams.Count; i++)
        {
            CameraStreamViewModel candidate = Streams[i];
            if (candidate.Matches(snapshot))
            {
                return candidate;
            }
        }

        return null;
    }

    private void Tick()
    {
        bool had = HasCameras;
        for (int i = Streams.Count - 1; i >= 0; i--)
        {
            CameraStreamViewModel stream = Streams[i];
            if (!stream.Tick(IsFrozen))
            {
                _expired[(stream.ModuleId, stream.StreamId)] = stream.LastSequence;
                Streams.RemoveAt(i);
            }
        }

        if (had != HasCameras)
        {
            OnPropertyChanged(HasCamerasArgs);
        }
    }

    private void RemoveMissing()
    {
        for (int i = Streams.Count - 1; i >= 0; i--)
        {
            CameraStreamViewModel stream = Streams[i];
            if (!_live.Contains((stream.ModuleId, stream.StreamId)))
            {
                stream.Clear();
                Streams.RemoveAt(i);
            }
        }

        if (_expired.Count > 0)
        {
            _expiredToRemove.Clear();
            foreach ((Guid ModuleId, string StreamId) key in _expired.Keys)
            {
                if (!_live.Contains(key))
                {
                    _expiredToRemove.Add(key);
                }
            }

            for (int i = 0; i < _expiredToRemove.Count; i++)
            {
                _expired.Remove(_expiredToRemove[i]);
            }

            _expiredToRemove.Clear();
        }
    }

    [RelayCommand]
    private void ToggleBlur() => IsBlurred = !IsBlurred;
}
