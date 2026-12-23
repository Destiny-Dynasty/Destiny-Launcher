using System.Net.Http;

namespace DestinyLauncher.Services;

// Owned by one attempt. A pause never suspends Java or a worker holding a UI lock.
public sealed class LaunchControl(Action<(string status, double value)> report, Func<long, Task<bool>>? keepDownloads = null)
    : IProgress<(string status, double value)>
{
    private readonly IProgress<(string status, double value)> _progress = new Progress<(string, double)>(report);
    public static string CleanupMessage(long bytes)
    {
        var size = bytes >= 1048576 ? $"{bytes / 1048576d:0.#} MB" : $"{Math.Max(1, Math.Ceiling(bytes / 1024d))} KB";
        return $"¿Eliminar los {size} de archivos verificados que aún no se han instalado? Puedes conservarlos para el próximo intento. Tus instalaciones y partidas se mantienen.";
    }
    private TaskCompletionSource? _paused;
    public bool IsPaused => Volatile.Read(ref _paused) != null;
    public (string status, double value) Latest { get; private set; }
    public void Report((string status, double value) update) => _progress.Report(update);
    public void Pause((string status, double value) latest)
    {
        Latest = latest;
        Interlocked.CompareExchange(ref _paused, new(TaskCreationOptions.RunContinuationsAsynchronously), null);
    }
    public void Resume() => Interlocked.Exchange(ref _paused, null)?.TrySetResult();
    internal Task<bool> KeepAsync(long bytes) => keepDownloads?.Invoke(bytes) ?? Task.FromResult(false);
    public static Task CheckpointAsync(IProgress<(string, double)>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return progress is LaunchControl control && Volatile.Read(ref control._paused) is { } gate
            ? gate.Task.WaitAsync(token) : Task.CompletedTask;
    }

    // CmlLib owns the copy loop. Gate the response stream as well as new requests,
    // including Fabric metadata requests whose API has no cancellation parameter.
    internal static HttpClient Client(IProgress<(string, double)> progress, CancellationToken token)
        => new(new TransferHandler(progress, token, new HttpClientHandler()));

    internal sealed class TransferHandler(IProgress<(string, double)> progress, CancellationToken operation, HttpMessageHandler inner)
        : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(operation, token);
            await CheckpointAsync(progress, linked.Token).ConfigureAwait(false);
            var response = await base.SendAsync(request, linked.Token).ConfigureAwait(false);
            try
            {
                var content = response.Content;
                // Some handlers compute the size lazily. CmlLib sizes its copy from this header.
                var length = content.Headers.ContentLength;
                var stream = await content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false);
                var wrapped = new StreamContent(new TransferStream(stream, content, progress, operation));
                foreach (var header in content.Headers) wrapped.Headers.TryAddWithoutValidation(header.Key, header.Value);
                if (length.HasValue) wrapped.Headers.ContentLength = length;
                response.Content = wrapped;
                return response;
            }
            catch { response.Dispose(); throw; }
        }
    }

    private sealed class TransferStream(Stream source, HttpContent owner, IProgress<(string, double)> progress, CancellationToken operation) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, operation).GetAwaiter().GetResult();
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            using var linked = token.CanBeCanceled && token != operation ? CancellationTokenSource.CreateLinkedTokenSource(operation, token) : null;
            var cancel = linked?.Token ?? operation;
            await CheckpointAsync(progress, cancel).ConfigureAwait(false);
            return await source.ReadAsync(buffer, cancel).ConfigureAwait(false);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) owner.Dispose();
            base.Dispose(disposing);
        }
    }
}
