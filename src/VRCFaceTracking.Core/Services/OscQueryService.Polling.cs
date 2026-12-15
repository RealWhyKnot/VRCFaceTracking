using System.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace VRCFaceTracking.Core.Services;

public sealed partial class OscQueryService
{
    internal static int PollBackoffTicks(int consecutiveNotFound) =>
        consecutiveNotFound < 1 ? 0 : Math.Min((1 << Math.Min(consecutiveNotFound, 4)) - 1, MaxPollBackoffTicks);

    private sealed class PollState
    {
        public IPEndPoint? Endpoint { get; private set; }
        public string? LastId { get; set; }
        public int NotFound { get; set; }
        public int Skip { get; set; }
        public int Failures { get; set; }

        public void SetEndpoint(IPEndPoint? endpoint, Action? changed)
        {
            if (Equals(Endpoint, endpoint))
            {
                return;
            }

            if (Endpoint != null)
            {
                changed?.Invoke();
            }

            Endpoint = endpoint;
            LastId = null;
            NotFound = 0;
            Skip = 0;
            Failures = 0;
        }

        public void Miss(Exception? error, Action? unavailable)
        {
            NotFound = error is HttpRequestException { StatusCode: HttpStatusCode.NotFound } ? NotFound + 1 : 0;
            Skip = PollBackoffTicks(NotFound);
            if (++Failures >= 2)
            {
                unavailable?.Invoke();
            }
        }
    }

    internal static async Task PollAvatarIdAsync(
        Func<IPEndPoint?> endpoint,
        Func<IPEndPoint, CancellationToken, Task<string?>> fetchId,
        Func<string?> loadedId,
        Func<string, Task<bool>> load,
        TimeSpan interval,
        ILogger logger,
        CancellationToken cancellationToken,
        Action? unavailable = null,
        Action? endpointChanged = null)
    {
        var state = new PollState();
        try
        {
            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                state.SetEndpoint(endpoint(), endpointChanged);
                if (state.Endpoint is not { } target)
                {
                    continue;
                }

                if (state.Skip > 0)
                {
                    state.Skip--;
                    continue;
                }

                try
                {
                    string? id = await fetchId(target, cancellationToken).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        state.Miss(error: null, unavailable);
                        continue;
                    }

                    if (state.Failures > 0)
                    {
                        LogDiagAvatarPollRecovered(logger, target);
                        state.Failures = 0;
                    }

                    await PollConfigAsync(state, id, loadedId(), load, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e) when (!cancellationToken.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or JsonException)
                {
                    state.Miss(e, unavailable);
                    if (state.Failures == 1)
                    {
                        LogDiagAvatarPollFailed(logger, target, e.Message);
                    }
                }
            }
        }
        catch (Exception e) when (cancellationToken.IsCancellationRequested && e is OperationCanceledException or HttpRequestException or JsonException)
        {
            return;
        }
    }

    private static async Task PollConfigAsync(PollState state, string id, string? loadedId, Func<string, Task<bool>> load, CancellationToken cancellationToken)
    {
        bool pending = !string.Equals(id, loadedId, StringComparison.Ordinal);
        if (!pending || !string.Equals(id, state.LastId, StringComparison.Ordinal))
        {
            state.NotFound = 0;
        }

        state.LastId = id;
        if (pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            state.NotFound = await load(id).ConfigureAwait(false) ? 0 : state.NotFound + 1;
            state.Skip = PollBackoffTicks(state.NotFound);
        }
    }

    private sealed class AvatarPoll : BackgroundService
    {
        private readonly OscQueryService _owner;
        private long _revision;
        private IPEndPoint? _target;

        public AvatarPoll(OscQueryService owner)
        {
            _owner = owner;
        }

        private Task<string?> FetchAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
        {
            _target = endpoint;
            _revision = Volatile.Read(ref _owner._revision);
            return _owner._oscQueryConfigParser.GetAvatarIdAsync(endpoint, cancellationToken);
        }

        private bool IsCurrent => Equals(_target, _owner._multicastDnsService.VrchatClientEndpoint);

        protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
            PollAvatarIdAsync(
                () => _owner._multicastDnsService.VrchatClientEndpoint,
                FetchAsync,
                () => _owner._retryRefresh || !Equals(_owner._current.Source, _target) ? null : _owner._current.Info.Id,
                id => IsCurrent ? _owner.HandleNewAvatarAsync(id, stoppingToken, revision: _revision) : Task.FromResult(true),
                _owner.AvatarPollInterval,
                _owner._logger,
                stoppingToken,
                () => _owner.LoseAvatar(_revision),
                _owner.OnClientChanged);
    }
}
