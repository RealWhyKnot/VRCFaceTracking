using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VRCFaceTracking.Core.Library;
using VRCFaceTracking.Core.Sandboxing.Ipc;
using VRCFaceTracking.Core.Types;
using VRCFaceTracking.Helpers;

namespace VRCFaceTracking.ViewModels;

internal sealed partial class CameraStreamViewModel
{
    private void QueueDecode(CameraStreamSnapshot snapshot)
    {
        lock (_gate)
        {
            _pending = snapshot;
            _pendingGeneration = _generation;
            if (_decodeRunning)
            {
                return;
            }

            _decodeRunning = true;
        }

        StartDecodeLoop();
    }

    private void StartDecodeLoop()
    {
        bool started = false;
        try
        {
            _decoding.Run(_decodeLoop);
            started = true;
        }
        finally
        {
            if (!started)
            {
                lock (_gate)
                {
                    _decodeRunning = false;
                }
            }
        }
    }

    private void DecodeLoop()
    {
        bool finished = false;
        try
        {
            DecodePending();
            finished = true;
        }
        finally
        {
            if (!finished)
            {
                RecoverDecode();
            }
        }
    }

    private void RecoverDecode()
    {
        lock (_gate)
        {
            if (_pending == null)
            {
                _decodeRunning = false;
                return;
            }
        }

        StartDecodeLoop();
    }

    private void DecodePending()
    {
        while (true)
        {
            CameraStreamSnapshot snapshot;
            int generation;
            lock (_gate)
            {
                if (_pending == null)
                {
                    _decodeRunning = false;
                    return;
                }

                snapshot = _pending;
                generation = _pendingGeneration;
                _pending = null;
            }

            if (snapshot.Format != CameraPixelFormat.Jpeg)
            {
                DecodeRawOnWorker(snapshot, generation);
                continue;
            }

            Bitmap? decoded = JpegHeader.Fits(snapshot.Data.Span, ImageFrameV2Packet.MaxDimension)
                ? Checked(_decoding.Decode(snapshot.Data))
                : null;
            Bitmap? dropped;
            bool post = false;
            lock (_gate)
            {
                if (generation != _generation)
                {
                    dropped = decoded;
                }
                else
                {
                    dropped = _ready;
                    _ready = decoded;
                    _hasReady = true;
                    _hasReadyRaw = false;
                    _readyGeneration = generation;
                    post = !_deliveryPosted;
                    _deliveryPosted = true;
                }
            }

            dropped?.Dispose();
            if (post)
            {
                _decoding.Post(_deliver);
            }
        }
    }

    private void DecodeRawOnWorker(CameraStreamSnapshot snapshot, int generation)
    {
        int width = snapshot.Width;
        int height = snapshot.Height;
        int bytes = width * height * CameraPixels.BytesPerPixel;
        if (_workerScratch.Length < bytes)
        {
            _workerScratch = new byte[bytes];
        }

        CameraPixels.ToBgra(snapshot.Format, snapshot.Data.Span, width * height, _workerScratch);
        Bitmap? dropped = null;
        bool post = false;
        lock (_gate)
        {
            if (generation == _generation)
            {
                dropped = _ready;
                _ready = null;
                _hasReady = false;
                (_workerScratch, _readyRawScratch) = (_readyRawScratch, _workerScratch);
                _readyRawWidth = width;
                _readyRawHeight = height;
                _hasReadyRaw = true;
                _readyGeneration = generation;
                post = !_deliveryPosted;
                _deliveryPosted = true;
            }
        }

        dropped?.Dispose();
        if (post)
        {
            _decoding.Post(_deliver);
        }
    }

    private static Bitmap? Checked(Bitmap? decoded)
    {
        if (decoded == null)
        {
            return null;
        }

        PixelSize size = decoded.PixelSize;
        if (size.Width >= 1 && size.Width <= ImageFrameV2Packet.MaxDimension && size.Height >= 1 && size.Height <= ImageFrameV2Packet.MaxDimension)
        {
            return decoded;
        }

        decoded.Dispose();
        return null;
    }

    private void Deliver()
    {
        Bitmap? decoded = null;
        bool isRaw = false;
        int rawWidth = 0;
        int rawHeight = 0;
        bool current;
        lock (_gate)
        {
            _deliveryPosted = false;
            if (_hasReadyRaw)
            {
                isRaw = true;
                rawWidth = _readyRawWidth;
                rawHeight = _readyRawHeight;
                current = _readyGeneration == _generation;
                (_scratch, _readyRawScratch) = (_readyRawScratch, _scratch);
                _hasReadyRaw = false;
            }
            else if (_hasReady)
            {
                decoded = _ready;
                current = _readyGeneration == _generation;
                _ready = null;
                _hasReady = false;
            }
            else
            {
                return;
            }
        }

        if (!current || (_frozen && Source != null))
        {
            decoded?.Dispose();
            return;
        }

        if (isRaw)
        {
            _width = rawWidth;
            _height = rawHeight;
            FrameWidth = WidthFor(rawWidth, rawHeight);
            CommitRaw(rawWidth, rawHeight, _scratch);
            SetDetail(_frozen);
            return;
        }

        DeliverDecoded(decoded);
    }

    private void DeliverDecoded(Bitmap? decoded)
    {
        if (decoded == null)
        {
            DropSource();
            SetDetail(_frozen);
            return;
        }

        PixelSize size = decoded.PixelSize;
        _width = size.Width;
        _height = size.Height;
        FrameWidth = WidthFor(size.Width, size.Height);
        Bitmap? previous = _decoded;
        WriteableBitmap? front = _front;
        WriteableBitmap? back = _back;
        _decoded = decoded;
        _front = null;
        _back = null;
        SetSource(decoded);
        previous?.Dispose();
        front?.Dispose();
        back?.Dispose();
        SetDetail(_frozen);
    }

    internal sealed class Decoding
    {
        public static readonly Decoding Default = new(
            work => ThreadPool.QueueUserWorkItem(static run => run(), work, preferLocal: false),
            work => Dispatcher.UIThread.Post(work),
            DecodeJpeg);

        public Decoding(Action<Action> run, Action<Action> post, Func<ReadOnlyMemory<byte>, Bitmap?> decode)
        {
            Run = run;
            Post = post;
            Decode = decode;
        }

        public Action<Action> Run { get; }

        public Action<Action> Post { get; }

        public Func<ReadOnlyMemory<byte>, Bitmap?> Decode { get; }

        public static Bitmap? DecodeJpeg(ReadOnlyMemory<byte> data)
        {
            try
            {
                using MemoryStream stream = MemoryMarshal.TryGetArray(data, out ArraySegment<byte> segment)
                    ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
                    : new MemoryStream(data.ToArray(), writable: false);
                return new Bitmap(stream);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidDataException or InvalidOperationException or IOException or NotSupportedException or OutOfMemoryException or OverflowException or ExternalException)
            {
                return null;
            }
        }
    }
}
