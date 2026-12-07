using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Infrastructure.Ingest.Jobs;

/// <summary>
/// ADR 0018 §4: every request of a download job. Only https to a host on the allow-list (plain http only to loopback, in tests); redirects
/// are followed by hand and each target is checked again, so a redirect can never leave the list. A file is written to <c>&lt;name&gt;.part</c>
/// and resumed with a range request (and <c>If-Range</c> on the server's ETag, so a changed file starts over); it may never exceed the
/// announced length or <see cref="WorkerOptions.MaxFileBytes"/>.
/// </summary>
public sealed class SourceDownloader(HttpClient http, WorkerOptions options)
{
    private const int MaxRedirects = 5;
    private const int Attempts = 3;
    private const int BufferSize = 1 << 20;

    /// <summary>A download that receives nothing for this long is treated as a cut connection (and resumed).</summary>
    internal static TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>The handler a <see cref="SourceDownloader"/>'s client must use: no automatic redirects, no cookies.</summary>
    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(30),
    };

    public bool IsAllowed(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || uri.UserInfo.Length > 0) return false;
        // https on its default port only (review 4.1, L4): another port on a listed host is another service.
        var https = uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort;
        var loopbackHttp = options.AllowLoopbackHttp && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
        // End-to-end tests (environment Testing only, WorkerOptions.FromConfiguration): exactly the fixture origin, nothing else.
        if (options.FixtureOrigin is { } fixture && Uri.Compare(uri, fixture, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)
        {
            return true;
        }

        return (https || loopbackHttp) && options.AllowedHosts.Any(h => string.Equals(h, uri.IdnHost, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A small text resource (LATEST, a checksum list, a listing), at most <paramref name="maxBytes"/> bytes of UTF-8.</summary>
    public async Task<string> GetTextAsync(Uri uri, int maxBytes, CancellationToken cancellationToken)
    {
        using var timeout = SmallRequestTimeout(cancellationToken);
        cancellationToken = timeout.Token;
        using var response = await SendAsync(uri, HttpMethod.Get, null, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.OK);
        if (response.Content.Headers.ContentLength > maxBytes) throw TooLarge(uri);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes) throw TooLarge(uri);
            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>The file's length from a HEAD request; refused above the size cap.</summary>
    public async Task<long> GetLengthAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var timeout = SmallRequestTimeout(cancellationToken);
        cancellationToken = timeout.Token;
        using var response = await SendAsync(uri, HttpMethod.Head, null, cancellationToken).ConfigureAwait(false);
        Expect(response, HttpStatusCode.OK);
        var length = response.Content.Headers.ContentLength
            ?? throw new JobFailedException(JobErrorCodes.SourceUnavailable, $"{Describe(uri)} announced no length.");
        return length <= options.MaxFileBytes ? length : throw TooLarge(uri);
    }

    /// <summary>
    /// Downloads to <paramref name="target"/><c>.part</c>, resuming what is there; retries a cut connection twice. Returns the part's path once
    /// it holds exactly <paramref name="length"/> bytes. <paramref name="progress"/> gets the bytes on disk.
    /// </summary>
    public async Task<string> DownloadAsync(Uri uri, string target, long length, Func<long, Task> progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentNullException.ThrowIfNull(progress);
        if (length > options.MaxFileBytes) throw TooLarge(uri);
        var part = target + ".part";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadOnceAsync(uri, part, length, progress, cancellationToken).ConfigureAwait(false);
                return part;
            }
            catch (Exception ex) when (attempt < Attempts && ex is HttpRequestException or IOException && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>SHA-256 of a file, lowercase hex; <paramref name="progress"/> gets the bytes read.</summary>
    public static async Task<string> Sha256Async(string path, Func<long, Task> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        var buffer = new byte[BufferSize];
        long done = 0;
        var reported = Environment.TickCount64;
        int read;
        while ((read = await file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            done += read;
            if (Environment.TickCount64 - reported > 1000)
            {
                reported = Environment.TickCount64;
                await progress(done).ConfigureAwait(false);
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private async Task DownloadOnceAsync(Uri uri, string part, long length, Func<long, Task> progress, CancellationToken cancellationToken)
    {
        var etagFile = part + ".etag";
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > length)
        {
            File.Delete(part);
            have = 0;
        }

        if (have == length) return;
        var etag = have > 0 && File.Exists(etagFile) ? await File.ReadAllTextAsync(etagFile, cancellationToken).ConfigureAwait(false) : null;
        using var response = await SendAsync(uri, HttpMethod.Get, request =>
        {
            if (have == 0) return;
            request.Headers.Range = new RangeHeaderValue(have, null);
            if (etag is not null && EntityTagHeaderValue.TryParse(etag, out var tag)) request.Headers.IfRange = new RangeConditionHeaderValue(tag);
        }, cancellationToken).ConfigureAwait(false);

        FileMode mode;
        if (response.StatusCode == HttpStatusCode.PartialContent && have > 0)
        {
            var range = response.Content.Headers.ContentRange;
            if (range is not { From: { } from, Length: { } total } || from != have || total != length)
            {
                throw new JobFailedException(JobErrorCodes.SourceUnavailable, $"{Describe(uri)} answered a range that does not fit the file.");
            }

            mode = FileMode.Append;
        }
        else
        {
            Expect(response, HttpStatusCode.OK);
            if (response.Content.Headers.ContentLength is { } announced && announced != length)
            {
                throw new JobFailedException(JobErrorCodes.SourceUnavailable, $"{Describe(uri)} changed length since it was checked.");
            }

            have = 0;
            mode = FileMode.Create;
            if (response.Headers.ETag is { } newTag) await File.WriteAllTextAsync(etagFile, newTag.ToString(), cancellationToken).ConfigureAwait(false);
            else File.Delete(etagFile);
        }

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var file = new FileStream(part, mode, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        var buffer = new byte[BufferSize];
        var reported = Environment.TickCount64;
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        while (true)
        {
            idle.CancelAfter(IdleTimeout);
            int read;
            try
            {
                read = await source.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException($"{Describe(uri)}: no data for {IdleTimeout.TotalSeconds} s.");
            }

            if (read == 0) break;
            if (have + read > length)
            {
                await file.DisposeAsync().ConfigureAwait(false);
                File.Delete(part);
                throw TooLarge(uri);
            }

            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            have += read;
            if (Environment.TickCount64 - reported > 1000)
            {
                reported = Environment.TickCount64;
                await progress(have).ConfigureAwait(false);
            }
        }

        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
        await progress(have).ConfigureAwait(false);
        if (have != length) throw new IOException($"{Describe(uri)}: the connection ended after {have} of {length} bytes.");
    }

    /// <summary>A listing, checksum list or HEAD gets a minute; a stalled server then fails the job instead of holding it forever.</summary>
    private static CancellationTokenSource SmallRequestTimeout(CancellationToken cancellationToken)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        return timeout;
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, HttpMethod method, Action<HttpRequestMessage>? configure, CancellationToken cancellationToken)
    {
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!IsAllowed(uri))
            {
                throw new JobFailedException(JobErrorCodes.HostNotAllowed,
                    $"Refused to contact {uri.IdnHost}: not on the worker's allow-list (Worker__AllowedHosts).");
            }

            using var request = new HttpRequestMessage(method, uri);
            configure?.Invoke(request);
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
            {
                response.Dispose();
                uri = new Uri(uri, location);
                continue;
            }

            return response;
        }

        throw new JobFailedException(JobErrorCodes.SourceUnavailable, $"{Describe(uri)}: too many redirects.");
    }

    private static void Expect(HttpResponseMessage response, HttpStatusCode status)
    {
        if (response.StatusCode != status)
        {
            throw new JobFailedException(JobErrorCodes.SourceUnavailable,
                $"{Describe(response.RequestMessage?.RequestUri)} answered HTTP {((int)response.StatusCode).ToString(CultureInfo.InvariantCulture)}.");
        }
    }

    private JobFailedException TooLarge(Uri uri) => new(JobErrorCodes.FileTooLarge,
        $"{Describe(uri)} is larger than allowed ({ByteSize.Format(options.MaxFileBytes)}, Worker__MaxFileBytes).");

    /// <summary>Host and file name for the job log; never a query string.</summary>
    internal static string Describe(Uri? uri) => uri is null ? "The source" : $"{uri.IdnHost}/{Path.GetFileName(uri.AbsolutePath)}";
}
