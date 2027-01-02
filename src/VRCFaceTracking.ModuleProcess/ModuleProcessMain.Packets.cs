using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core;
using VRCFaceTracking.Core.Sandboxing;
using VRCFaceTracking.Core.Sandboxing.Ipc;
using VRCFaceTracking.Core.Types;

namespace VRCFaceTracking.ModuleProcess;

internal sealed partial class ModuleProcessMain
{
    private static void OnHostPacket(IpcPacket packet, ExtTrackingModule trackingModule, ModuleAssembly moduleAssembly, VrcftSandboxClient client, ILogger fileLogger)
    {
        Connected = true;
        ConnectionTimer?.Change(TimeSpan.FromSeconds(ConnectedTimeoutSeconds), Timeout.InfiniteTimeSpan);

        switch (packet.GetPacketType())
        {
            case IpcPacket.PacketType.EventGetSupported:
                ReplySupported(trackingModule);
                break;
            case IpcPacket.PacketType.EventInit:
                InitializeModule((EventInitPacket)packet, trackingModule, moduleAssembly, client, fileLogger);
                break;
            case IpcPacket.PacketType.EventTeardown:
                TeardownModule(trackingModule, moduleAssembly, client);
                break;
            case IpcPacket.PacketType.EventUpdate:
                QueueLatestUpdate();
                break;
            case IpcPacket.PacketType.EventSetImageStream:
                bool enabled = ((EventSetImageStreamPacket)packet).Enabled;
                ImageStreamEnabled = enabled;
                if (!enabled)
                {
                    ClearPendingCameraFrames();
                }
                break;
            case IpcPacket.PacketType.EventCameraControl:
                CameraControls.Enqueue(((CameraControlPacket)packet).Command, trackingModule as IModuleCameraControl, fileLogger);
                break;
            case IpcPacket.PacketType.EventUpdateStatus:
                ApplyStatus((EventStatusUpdatePacket)packet, trackingModule);
                break;
            case IpcPacket.PacketType.EventSetVerbose:
                SetVerbose(((EventSetVerbosePacket)packet).Verbose);
                break;
            case IpcPacket.PacketType.Unknown:
            case IpcPacket.PacketType.Handshake:
            case IpcPacket.PacketType.SplitPacketChunk:
            case IpcPacket.PacketType.EventLog:
            case IpcPacket.PacketType.ReplyGetSupported:
            case IpcPacket.PacketType.ReplyInit:
            case IpcPacket.PacketType.ReplyUpdate:
            case IpcPacket.PacketType.ReplyTeardown:
            case IpcPacket.PacketType.DebugStreamFrame:
            case IpcPacket.PacketType.DebugStreamFrameV2:
            default:
                break;
        }
    }

    private static void ReplySupported(ExtTrackingModule trackingModule)
    {
        (bool supportsEye, bool supportsExpression) = trackingModule.Supported;
        PacketsToSend.Enqueue(new ReplySupportedPacket()
        {
            EyeAvailable = supportsEye,
            ExpressionAvailable = supportsExpression,
        });
        Wakeup.Set();
    }

    private static void InitializeModule(EventInitPacket init, ExtTrackingModule trackingModule, ModuleAssembly moduleAssembly, VrcftSandboxClient client, ILogger fileLogger)
    {
        if (Interlocked.CompareExchange(ref ModuleInitialized, 1, 0) != 0)
        {
            return;
        }

        bool eyeSuccess, expressionSuccess;
        try
        {
            (eyeSuccess, expressionSuccess) = trackingModule.Initialize(init.EyeAvailable, init.ExpressionAvailable);
        }
        catch (MissingMethodException)
        {
            Interlocked.Exchange(ref ModuleInitialized, 0);
            LogDoesNotProperlyImplementExtTrackingModule(Logger, trackingModule.GetType().Name);
            return;
        }

        var updateCts = new CancellationTokenSource();
        moduleAssembly.UpdateCts = updateCts;
        CancellationToken updateToken = updateCts.Token;
        UpdateThread = new Thread(() => RunUpdateLoop(trackingModule, client, fileLogger, updateToken))
        {
            IsBackground = true,
        };
        UpdateThread.Start();

        PacketsToSend.Enqueue(new ReplyInitPacket()
        {
            EyeSuccess = eyeSuccess,
            ExpressionSuccess = expressionSuccess,
            ModuleInformationName = trackingModule.ModuleInformation.Name,
            IconDataStreams = trackingModule.ModuleInformation.StaticImages ?? [],
        });
        Wakeup.Set();
    }

    private static void EnqueueCameraV2Frame(string streamId, IpcPacket packet) =>
        EnqueueCameraFrame("v2:" + streamId, packet);

    private static void RunUpdateLoop(ExtTrackingModule trackingModule, VrcftSandboxClient client, ILogger fileLogger, CancellationToken cancellationToken)
    {
        var controls = trackingModule as IModuleCameraControl;
        CameraFrameForwarder? forwarder = trackingModule is ICameraStreamProvider provider
            ? new CameraFrameForwarder(provider, CameraControls.SupportedBy(controls, fileLogger), EnqueueCameraV2Frame, logger: fileLogger)
            : null;
        byte[] scratch = new byte[ReplyUpdatePacket.PayloadSize];
        var timerResolution = new TimerResolutionHold(Logger);
        UpdateLoopDiagnostics? diagnostics = Logger.IsEnabled(LogLevel.Debug) ? new UpdateLoopDiagnostics(Logger) : null;
        bool sendFailing = false;
        int unchangedTicks = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            long t0 = Stopwatch.GetTimestamp();
            if (controls != null)
            {
                CameraControls.Drain(controls, fileLogger);
            }

            trackingModule.Update();
            long t1 = Stopwatch.GetTimestamp();

            if (ImageStreamEnabled && forwarder != null)
            {
                forwarder.Tick();
            }

            using (UnifiedTracking.LockData())
            {
                _ = UnifiedTracking.Data.Eye.UpdateDilationBounds();
                ReplyUpdatePacket.CopyToScratch(UnifiedTracking.Data, scratch);
            }

            var changed = ReplyUpdatePacket.CreateIfChanged(scratch, t1, Latest);
            if (changed != null)
            {
                unchangedTicks = 0;
                PublishChangedSample(client, changed, t1, fileLogger, ref sendFailing, diagnostics);
            }
            else if (unchangedTicks < 24)
            {
                unchangedTicks++;
            }

            timerResolution.Observe(t1, changed != null);
            diagnostics?.Record(t0, t1);
            Thread.Sleep(AdaptiveSleepMs(unchangedTicks));
        }

        timerResolution.Release();
    }

    private static void PublishChangedSample(VrcftSandboxClient client, ReplyUpdatePacket changed, long timestamp, ILogger fileLogger, ref bool sendFailing, UpdateLoopDiagnostics? diagnostics)
    {
        Volatile.Write(ref Latest, changed);
        bool sent = TrySendUpdate(client, changed, fileLogger, logFailure: !sendFailing);
        sendFailing = !sent;
        if (sent)
        {
            Volatile.Write(ref LastSentSampleTicks, changed.SampleTicks);
            Volatile.Write(ref LastKeyframeTicks, timestamp);
        }

        diagnostics?.CountPush();
    }

    private static int AdaptiveSleepMs(int unchangedTicks) =>
        unchangedTicks < 8 ? 1
        : unchangedTicks < 24 ? 2
        : 4;

    private static bool TrySendUpdate(VrcftSandboxClient client, ReplyUpdatePacket packet, ILogger fileLogger, bool logFailure)
    {
        try
        {
            client.SendData(packet);
            return true;
        }
        catch (SocketException e)
        {
            if (logFailure)
            {
                LogUpdateSendsFailing(fileLogger, e.SocketErrorCode);
            }
            return false;
        }
    }

    private static void TeardownModule(ExtTrackingModule trackingModule, ModuleAssembly moduleAssembly, VrcftSandboxClient client)
    {
        LogReceivedTeardownPacket(Logger);
        moduleAssembly.UpdateCts?.Cancel();
        UpdateThread?.Join(TimeSpan.FromSeconds(2));
        trackingModule.Teardown();

        LogCancelledUpdateThreads(Logger);

        client.SendData(new ReplyTeardownPacket());

        LogSentTeardownAck(Logger);

        WaitForPackets = false;
        Wakeup.Set();
    }

    private static void QueueLatestUpdate()
    {
        ReplyUpdatePacket? latest = Volatile.Read(ref Latest);
        if (latest != null)
        {
            long now = Stopwatch.GetTimestamp();
            long lastSentSample = Volatile.Read(ref LastSentSampleTicks);
            long lastKeyframe = Volatile.Read(ref LastKeyframeTicks);
            bool unsent = latest.SampleTicks > lastSentSample;
            bool keepaliveDue = lastKeyframe == 0 || Stopwatch.GetElapsedTime(lastKeyframe, now).TotalMilliseconds >= KeyframeKeepaliveMs;
            if (unsent || keepaliveDue)
            {
                if (latest.SampleTicks > lastSentSample)
                {
                    Volatile.Write(ref LastSentSampleTicks, latest.SampleTicks);
                }

                Volatile.Write(ref LastKeyframeTicks, now);
                PacketsToSend.Enqueue(latest);
                Wakeup.Set();
            }
        }
        if (ImageStreamEnabled)
        {
            QueueImageFrame(UnifiedTracking.EyeImageData, ImageFrameUpdatePacket.EyeKind, EyeFrameTimer);
            QueueImageFrame(UnifiedTracking.LipImageData, ImageFrameUpdatePacket.LipKind, LipFrameTimer);
        }
    }

    private static void QueueImageFrame(Image image, byte kind, Stopwatch timer)
    {
        if (timer.ElapsedMilliseconds < ImageFrameIntervalMs)
        {
            return;
        }

        byte[]? data = image?.ImageData;
        (int x, int y) = image?.ImageSize ?? default;
        if (image is not { SupportsImage: true } || data == null ||
            x < 1 || y < 1 ||
            x > ImageFrameUpdatePacket.MaxDimension || y > ImageFrameUpdatePacket.MaxDimension ||
            data.Length != x * y * 4)
        {
            return;
        }

        timer.Restart();
        string key = kind == ImageFrameUpdatePacket.EyeKind ? "legacy:eye" : "legacy:lip";
        byte[] encoded = ImageFrameUpdatePacket.Encode(kind, x, y, data);
        EnqueueCameraFrame(key, new EncodedIpcPacket(IpcPacket.PacketType.DebugStreamFrame, encoded));
    }

    private static void ApplyStatus(EventStatusUpdatePacket status, ExtTrackingModule trackingModule)
    {
        trackingModule.Status = status.ModuleState;
        trackingModule.ModuleInformation.UsingEye = status.UsingEye;
        trackingModule.ModuleInformation.UsingExpression = status.UsingExpression;
        Volatile.Write(ref LastKeyframeTicks, 0);
    }

    private static void SetVerbose(bool verbose)
    {
        Gate.Set(verbose || BuildInfo.VerboseForced);
        LogFile?.WriteRaw($"verbose={Gate.Verbose} minimum={Gate.Minimum}");
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{ModuleName} does not properly implement ExtTrackingModule. Skipping.")]
    private static partial void LogDoesNotProperlyImplementExtTrackingModule(ILogger logger, string moduleName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tracking updates to the host are failing ({Error})")]
    private static partial void LogUpdateSendsFailing(ILogger logger, SocketError error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Received Teardown packet")]
    private static partial void LogReceivedTeardownPacket(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cancelled Update Threads")]
    private static partial void LogCancelledUpdateThreads(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent teardown ACK")]
    private static partial void LogSentTeardownAck(ILogger logger);
}
