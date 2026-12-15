using System.Net;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Osc.Query;
using VRCFaceTracking.Core.Params;
using AvatarRoutes = VRCFaceTracking.Core.Params.AvatarParameters;

namespace VRCFaceTracking.Core.Services;

public sealed partial class OscQueryService
{
    private readonly Lock _avatarLock = new();
    private volatile AvatarStatus _current = AvatarStatus.Waiting;
    private AvatarRequest? _pending;
    private string? _seenAvatarId;
    private bool? _reportedFullFaceTracking;
    private volatile bool _retryRefresh;
    private long _revision;

    private sealed record AvatarRequest(string? Id, IPEndPoint? Endpoint, bool? Native, CancellationTokenSource Cancellation);

    internal static bool IsAlreadyLoaded(string? newId, string? loadedId, bool? reportedFullFaceTracking, bool loadedFullFaceTracking) =>
        newId != null && string.Equals(newId, loadedId, StringComparison.Ordinal)
        && (reportedFullFaceTracking == null || reportedFullFaceTracking == loadedFullFaceTracking);

    internal void NoteAvatarId(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        string? previous = Interlocked.Exchange(ref _seenAvatarId, id);
        if (!string.Equals(previous, id, StringComparison.Ordinal))
        {
            if (previous != null)
            {
                VoiceActivity.ClearLevel();
            }

            _oscQueryConfigParser.NotifyAvatarChanged();
        }
    }

    private AvatarRequest? BeginRequest(string? id, bool? native, long? revision, bool reload, CancellationTokenSource source)
    {
        lock (_avatarLock)
        {
            if (source.IsCancellationRequested
                || (revision.HasValue && (revision.Value != _revision || _pending != null)))
            {
                return null;
            }

            IPEndPoint? endpoint = _multicastDnsService.VrchatClientEndpoint;
            bool sourceChanged = (_current.IsLoaded && !Equals(endpoint, _current.Source))
                || (_pending != null && !Equals(endpoint, _pending.Endpoint));
            bool differentId = id != null && !string.Equals(id, _seenAvatarId, StringComparison.Ordinal);
            if (differentId)
            {
                NoteAvatarId(id);
            }

            id ??= _seenAvatarId;
            if (differentId || sourceChanged || reload)
            {
                _reportedFullFaceTracking = null;
            }

            _reportedFullFaceTracking = native ?? _reportedFullFaceTracking;
            if (_pending is { } pending && Equals(pending.Endpoint, endpoint)
                && string.Equals(pending.Id, id, StringComparison.Ordinal) && pending.Native == _reportedFullFaceTracking)
            {
                return null;
            }

            if (!sourceChanged && _current.IsLoaded && IsAlreadyLoaded(id, _current.Info.Id, _reportedFullFaceTracking, _current.Info.FullFaceTracking))
            {
                if (!reload && !_retryRefresh)
                {
                    return null;
                }
            }
            else
            {
                ClearAvatar();
            }

            _pending?.Cancellation.Cancel();
            _revision++;
            _pending = new AvatarRequest(id, endpoint, _reportedFullFaceTracking, source);
            return _pending;
        }
    }

    internal async Task<bool> HandleNewAvatarAsync(string? newId, CancellationToken cancellationToken, bool? native = null,
        long? revision = null, bool reload = false)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime, cancellationToken);
        AvatarRequest? request = BeginRequest(newId, native, revision, reload, source);
        if (request == null)
        {
            return true;
        }

        try
        {
            IAvatarInfo? avatar = await LoadConfigAsync(request, request.Cancellation.Token).ConfigureAwait(false);
            lock (_avatarLock)
            {
                if (!ReferenceEquals(_pending, request) || request.Cancellation.IsCancellationRequested
                    || !Equals(request.Endpoint, _multicastDnsService.VrchatClientEndpoint))
                {
                    return true;
                }

                if (avatar == null || (request.Id != null && !string.Equals(request.Id, avatar.Id, StringComparison.Ordinal)))
                {
                    if (_retryRefresh)
                    {
                        ClearAvatar();
                    }

                    _retryRefresh = _current.IsLoaded;
                    return false;
                }

                ApplyAvatar(avatar, request);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFailedLoadAvatarConfiguration(_logger, ex);
            return true;
        }
        catch (OperationCanceledException) when (request.Cancellation.IsCancellationRequested)
        {
            return true;
        }
        finally
        {
            lock (_avatarLock)
            {
                if (ReferenceEquals(_pending, request))
                {
                    _pending = null;
                }
            }
        }
    }

    private async Task<IAvatarInfo?> LoadConfigAsync(AvatarRequest request, CancellationToken cancellationToken)
    {
        if (request.Endpoint is { } endpoint)
        {
            return await _oscQueryConfigParser.LoadAvatarAsync(endpoint, cancellationToken).ConfigureAwait(false);
        }

        (IAvatarInfo avatarInfo, List<Parameter> relevantParameters)? file = await _avatarConfigParser
            .ParseAvatarAsync(request.Id, skipParams: true, fullFaceTracking: request.Native == true, cancellationToken).ConfigureAwait(false);
        return file?.avatarInfo;
    }

    private void ApplyAvatar(IAvatarInfo info, AvatarRequest request)
    {
        _revision++;
        _retryRefresh = false;
        bool? native = request.Native;
        NoteAvatarId(info.Id);
        _httpHandler.HostInfoQueried -= HandleNewAvatarWrapper;
        if (native.HasValue && info is OscQueryAvatarInfo query)
        {
            query.FullFaceTracking = native.Value;
        }

        List<Parameter> outputs = AvatarRoutes.Reset(info.Parameters, info.FullFaceTracking, []);
        _binaryFaceDataSender.SetAvatar(info);
        PublishAvatar(new AvatarStatus(info, outputs, request.Endpoint), AvatarRoutes.Current);
    }

    private void OnClientChanged()
    {
        lock (_avatarLock)
        {
            IPEndPoint? source = _pending?.Endpoint ?? _current.Source;
            if (source != null && !Equals(source, _multicastDnsService.VrchatClientEndpoint))
            {
                LoseAvatar(revision: null);
            }
        }
    }

    private void LoseAvatar(long? revision)
    {
        lock (_avatarLock)
        {
            if (revision.HasValue && (revision.Value != _revision || (!_current.IsLoaded && _pending == null && _seenAvatarId == null)))
            {
                return;
            }

            _revision++;
            _pending?.Cancellation.Cancel();
            _pending = null;
            _retryRefresh = false;
            _seenAvatarId = null;
            _reportedFullFaceTracking = null;
            VoiceActivity.ClearLevel();
            ClearAvatar();
        }
    }

    private void ClearAvatar()
    {
        if (!_current.IsLoaded)
        {
            return;
        }

        _binaryFaceDataSender.SetAvatar(AvatarStatus.Waiting.Info);
        AvatarRoutes.Clear();
        PublishAvatar(AvatarStatus.Waiting, snapshot: null);
    }

    private void PublishAvatar(AvatarStatus status, AvatarParameterSnapshot? snapshot)
    {
        _current = status;
        _dispatcherService.Run(() =>
        {
            if (!ReferenceEquals(_current, status))
            {
                return;
            }

            Volatile.Write(ref _support, null);
            GapReport = null;
            Avatar = status;
            if (snapshot != null)
            {
                BeginGapReport(snapshot);
            }
        });
    }
}
