using MacroCull.Core.Imaging;
using MacroCull.Core.Library;
using SkiaSharp;

namespace MacroCull.App.Ui;

/// <summary>A decoded photo ready to show, with its focus-peaking overlay.</summary>
internal sealed class DisplayImage : IDisposable
{
    public DisplayImage(Bitmap full, Bitmap? peaking)
    {
        Full = full;
        Peaking = peaking;
    }

    public Bitmap Full { get; }

    public Bitmap? Peaking { get; }

    public void Dispose()
    {
        Full.Dispose();
        Peaking?.Dispose();
    }
}

/// <summary>Decodes full-size photos in the background and keeps the last few in memory.</summary>
internal sealed class ImageLoader : IDisposable
{
    // A 32.5 MP R7 frame is about 130 MB decoded, so keep only a handful.
    private const int Capacity = 3;
    private const int PeakingLongEdge = 3000;
    private static readonly Color PeakingColor = Color.FromArgb(230, 255, 40, 40);

    private readonly PhotoReader _reader;
    private readonly LinkedList<(string Key, Task<DisplayImage?> Task)> _entries = new();
    private readonly SemaphoreSlim _gate = new(2);
    private bool _disposed;

    public ImageLoader(PhotoReader reader) => _reader = reader;

    /// <summary>Gets the photo, decoding it if needed. <paramref name="keep"/> is never evicted by this call.</summary>
    public Task<DisplayImage?> Get(Shot shot, string? keep = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var node = _entries.First;
        while (node is not null)
        {
            if (node.Value.Key == shot.Id)
            {
                _entries.Remove(node);
                _entries.AddFirst(node);
                return node.Value.Task;
            }

            node = node.Next;
        }

        var task = Task.Run(async () =>
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                return Decode(shot);
            }
            finally
            {
                _gate.Release();
            }
        });
        _entries.AddFirst((shot.Id, task));
        Trim(keep ?? shot.Id);
        return task;
    }

    public void Prefetch(Shot shot, string keep) => _ = Get(shot, keep);

    public void Forget(string key)
    {
        var node = _entries.First;
        while (node is not null)
        {
            var next = node.Next;
            if (node.Value.Key == key)
            {
                _entries.Remove(node);
                DisposeLater(node.Value.Task);
            }

            node = next;
        }
    }

    public void Clear()
    {
        foreach (var entry in _entries)
        {
            DisposeLater(entry.Task);
        }

        _entries.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Clear();
    }

    private void Trim(string keep)
    {
        while (_entries.Count > Capacity)
        {
            var victim = _entries.Last!;
            if (victim.Value.Key == keep)
            {
                victim = victim.Previous!;
            }

            _entries.Remove(victim);
            DisposeLater(victim.Value.Task);
        }
    }

    private static void DisposeLater(Task<DisplayImage?> task) =>
        task.ContinueWith(t => t.Result?.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

    private DisplayImage? Decode(Shot shot)
    {
        using var full = _reader.DecodeForDisplay(shot);
        if (full is null)
        {
            return null;
        }

        var bitmap = BitmapConvert.ToBitmap(full);
        Bitmap? peaking = null;
        try
        {
            var scale = Math.Min(1.0, (double)PeakingLongEdge / Math.Max(full.Width, full.Height));
            var w = Math.Max(1, (int)Math.Round(full.Width * scale));
            var h = Math.Max(1, (int)Math.Round(full.Height * scale));
            using var small = scale < 1
                ? full.Resize(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), new SKSamplingOptions(SKFilterMode.Linear))
                : full.Copy();
            if (small is not null)
            {
                var (gray, _) = JpegDecoder.ToGray(small);
                peaking = BitmapConvert.MaskToOverlay(FocusPeaking.Mask(gray), gray.Width, gray.Height, PeakingColor);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            peaking = null;
        }

        return new DisplayImage(bitmap, peaking);
    }
}

/// <summary>Small thumbnails for the lists, decoded from the analysis thumbnails on demand.</summary>
internal sealed class ThumbCache : IDisposable
{
    private const int Capacity = 600;
    private const int LongEdge = 180;
    private readonly Dictionary<string, LinkedListNode<(string Key, Image Image)>> _map = [];
    private readonly LinkedList<(string Key, Image Image)> _order = new();

    public Image? Get(Shot shot)
    {
        if (_map.TryGetValue(shot.Id, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value.Image;
        }

        using var source = BitmapConvert.FromJpeg(shot.Thumbnail);
        if (source is null)
        {
            return null;
        }

        var scale = Math.Min(1.0, (double)LongEdge / Math.Max(source.Width, source.Height));
        var image = new Bitmap(source, Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
        node = _order.AddFirst((shot.Id, image));
        _map[shot.Id] = node;
        while (_order.Count > Capacity)
        {
            var last = _order.Last!;
            _order.RemoveLast();
            _map.Remove(last.Value.Key);
            last.Value.Image.Dispose();
        }

        return image;
    }

    public void Clear()
    {
        foreach (var (_, image) in _order)
        {
            image.Dispose();
        }

        _order.Clear();
        _map.Clear();
    }

    public void Dispose() => Clear();
}
