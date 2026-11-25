using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Security.Gpg;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Dn42Daemon.Daemon.Audit
{
    /// <summary>
    /// Signs the latest audit chain head and publishes checkpoint documents to a remote anchor.
    /// A periodic loop creates unsigned checkpoints and retries pending documents until they are acknowledged.
    /// </summary>
    public sealed partial class AuditAnchorService : IAsyncDisposable
    {
        /// <summary>
        /// Daemon configuration that supplies node identity and anchor endpoint settings.
        /// </summary>
        private readonly DaemonConfiguration _configuration;
        /// <summary>
        /// Node identity whose PGP key signs audit anchors.
        /// </summary>
        private readonly DaemonIdentity _identity;
        /// <summary>
        /// Audit log used to read the current chain head.
        /// </summary>
        private readonly AuditLog _audit;
        /// <summary>
        /// Optional GPG service used to create detached signatures.
        /// </summary>
        private readonly IGpgService? _gpg;
        /// <summary>
        /// Logger used for signing and publishing failures.
        /// </summary>
        private readonly ILogger<AuditAnchorService> _logger;
        /// <summary>
        /// Time provider used to timestamp generated checkpoints.
        /// </summary>
        private readonly TimeProvider _time;
        /// <summary>
        /// HTTP client used to publish checkpoint documents.
        /// </summary>
        private readonly HttpClient _http;
        /// <summary>
        /// Whether this service created and must dispose the HTTP client.
        /// </summary>
        private readonly bool _ownsHttpClient;
        /// <summary>
        /// Directory under storage where pending and sent anchor documents are kept.
        /// </summary>
        private readonly string _anchorDirectory;
        /// <summary>
        /// Cancellation source that stops the periodic anchor loop during disposal.
        /// </summary>
        private readonly CancellationTokenSource _cts = new();
        /// <summary>
        /// Background anchor loop, or null when the service has not been started.
        /// </summary>
        private Task? _loop;

        /// <summary>
        /// Initializes the audit anchor service and its storage paths.
        /// When no HTTP client is supplied, one is created with the configured anchor timeout.
        /// </summary>
        /// <param name="configuration">Daemon configuration containing anchor and storage options.</param>
        /// <param name="identity">Node PGP identity used to sign checkpoints.</param>
        /// <param name="audit">Audit log used to obtain the chain head.</param>
        /// <param name="gpg">Optional GPG service used for detached signing.</param>
        /// <param name="logger">Logger used for anchor warnings.</param>
        /// <param name="httpClient">Optional HTTP client supplied by the caller for publishing.</param>
        /// <param name="timeProvider">Optional time provider; the system clock is used when null.</param>
        /// <exception cref="ArgumentNullException">A required configuration, identity, audit, or logger argument is null.</exception>
        public AuditAnchorService(
            DaemonConfiguration configuration,
            DaemonIdentity identity,
            AuditLog audit,
            IGpgService? gpg,
            ILogger<AuditAnchorService> logger,
            HttpClient? httpClient = null,
            TimeProvider? timeProvider = null)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(identity);
            ArgumentNullException.ThrowIfNull(audit);
            ArgumentNullException.ThrowIfNull(logger);
            _configuration = configuration;
            _identity = identity;
            _audit = audit;
            _gpg = gpg;
            _logger = logger;
            _time = timeProvider ?? TimeProvider.System;
            _anchorDirectory = Path.Combine(configuration.Storage.Root, "audit", "anchors");
            if (httpClient is null)
            {
                _http = new HttpClient
                {
                    Timeout = TimeSpan.FromSeconds(configuration.AuditAnchor.TimeoutSeconds)
                };
                _ownsHttpClient = true;
            }
            else
            {
                _http = httpClient;
            }
        }

        /// <summary>
        /// Starts the periodic anchor loop when remote anchoring is enabled.
        /// Calling Start more than once is a no-op because only one loop is created.
        /// </summary>
        public void Start()
        {
            if (!_configuration.AuditAnchor.Enabled)
            {
                return;
            }

            _loop ??= RunAsync(_cts.Token);
        }

        /// <summary>
        /// Creates and publishes one signed audit checkpoint.
        /// The method returns false without publishing when anchoring is disabled, signing is unavailable, or the audit log is empty.
        /// </summary>
        /// <param name="cancellationToken">Token that cancels file and network operations.</param>
        /// <returns>True when every pending checkpoint was published; otherwise false.</returns>
        /// <exception cref="IOException">The checkpoint file cannot be written.</exception>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the anchor document.</exception>
        /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
        /// <exception cref="UnauthorizedAccessException">The checkpoint file cannot be written.</exception>
        public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
        {
            if (!_configuration.AuditAnchor.Enabled)
            {
                return false;
            }

            if (_gpg is null || string.IsNullOrWhiteSpace(_identity.PgpFingerprint))
            {
                LogSigningUnavailable(_logger);
                return false;
            }

            var head = _audit.GetHead();
            if (head is null)
            {
                return false;
            }

            var payload = new AuditAnchorPayload
            {
                NodeName = _configuration.NodeName,
                GeneratedAt = _time.GetUtcNow().ToUnixTimeSeconds(),
                EntryCount = head.Count,
                HeadHash = head.Entry.Hash,
                LastRequestId = head.Entry.RequestId,
                LastTimestamp = head.Entry.Timestamp.ToUniversalTime().ToString("O"),
                Month = head.Month
            };
            var canonical = AuditAnchorCanonicalizer.Build(payload);
            var signature = await _gpg.SignDetachedAsync(
                canonical,
                _identity.PgpFingerprint,
                cancellationToken).ConfigureAwait(false);
            if (!signature.Success)
            {
                LogSigningFailed(_logger, signature.Failure);
                return false;
            }

            var document = new AuditAnchorDocument
            {
                Payload = payload,
                SigningFingerprint = _identity.PgpFingerprint.ToUpperInvariant(),
                Signature = signature.Data
            };
            Directory.CreateDirectory(_anchorDirectory);
            var path = Path.Combine(
                _anchorDirectory,
                $"anchor-{payload.GeneratedAt}-{payload.HeadHash[..12]}.json");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(document, GetTypeInfo<AuditAnchorDocument>());
            await File.WriteAllBytesAsync(path, bytes, cancellationToken).ConfigureAwait(false);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return await PublishPendingAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Publishes unsent anchor documents and marks successfully accepted documents as sent.
        /// Failures for individual documents are logged and do not stop later documents from being attempted.
        /// </summary>
        /// <param name="cancellationToken">Token that cancels file and network operations.</param>
        /// <returns>True when all pending documents were published; otherwise false.</returns>
        /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
        public async Task<bool> PublishPendingAsync(CancellationToken cancellationToken)
        {
            if (!Directory.Exists(_anchorDirectory))
            {
                return false;
            }

            var pending = Directory.EnumerateFiles(_anchorDirectory, "anchor-*.json")
                .Where(path => !File.Exists(path + ".sent"))
                .OrderBy(static path => path, StringComparer.Ordinal)
                .Take(Math.Max(1, _configuration.AuditAnchor.MaxPending))
                .ToList();
            var allPublished = true;
            foreach (var path in pending)
            {
                try
                {
                    var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                    var document = JsonSerializer.Deserialize(bytes, GetTypeInfo<AuditAnchorDocument>());
                    if (document is null || !await PostAsync(bytes, cancellationToken).ConfigureAwait(false))
                    {
                        allPublished = false;
                        continue;
                    }

                    await File.WriteAllTextAsync(path + ".sent", string.Empty, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogPublishFailed(_logger, exception, path);
                    allPublished = false;
                }
            }

            return allPublished;
        }

        /// <summary>
        /// Posts one serialized anchor document to the configured remote endpoint.
        /// Node and protocol version headers are added, along with a bearer token when configured.
        /// </summary>
        /// <param name="bytes">Serialized anchor document to publish.</param>
        /// <param name="cancellationToken">Token that cancels the HTTP request.</param>
        /// <returns>True when the endpoint accepts the document; otherwise false.</returns>
        /// <exception cref="HttpRequestException">The HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">The HTTP request is canceled.</exception>
        private async Task<bool> PostAsync(byte[] bytes, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _configuration.AuditAnchor.Endpoint)
            {
                Content = new ByteArrayContent(bytes)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            request.Headers.Add("X-Dn42-Anchor-Version", "1");
            request.Headers.Add("X-Dn42-Node", _configuration.NodeName);
            if (!string.IsNullOrWhiteSpace(_configuration.AuditAnchor.BearerToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue(
                    "Bearer",
                    _configuration.AuditAnchor.BearerToken);
            }

            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            LogRemoteRejected(_logger, (int)response.StatusCode);
            return false;
        }

        /// <summary>
        /// Runs the periodic anchor loop until cancellation is requested.
        /// Failures in individual cycles are logged so the loop continues running.
        /// </summary>
        /// <param name="cancellationToken">Token that stops the periodic timer.</param>
        /// <returns>A task that completes when the loop is stopped.</returns>
        /// <exception cref="OperationCanceledException">The loop is stopped by cancellation.</exception>
        private async Task RunAsync(CancellationToken cancellationToken)
        {
            var interval = TimeSpan.FromSeconds(Math.Max(5, _configuration.AuditAnchor.IntervalSeconds));
            using var timer = new PeriodicTimer(interval);
            try
            {
                while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    try
                    {
                        await RunOnceAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        LogLoopFailed(_logger, exception);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }

        /// <summary>
        /// Stops the anchor loop, releases the cancellation source, and disposes an owned HTTP client.
        /// </summary>
        /// <returns>A value task that completes after the loop has stopped and resources are released.</returns>
        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            if (_loop is not null)
            {
                try
                {
                    await _loop.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            _cts.Dispose();
            if (_ownsHttpClient)
            {
                _http.Dispose();
            }
        }

        /// <summary>
        /// Resolves source-generated JSON metadata for a contract type.
        /// AOT serialization relies on this metadata instead of reflection.
        /// </summary>
        /// <typeparam name="T">Contract type whose metadata is requested.</typeparam>
        /// <returns>Source-generated metadata for T.</returns>
        /// <exception cref="InvalidOperationException">No JSON type information is registered for T.</exception>
        private static System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }

        /// <summary>
        /// Warns that audit anchors cannot be signed because the node PGP identity is unavailable.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Audit anchor signing is unavailable (no node PGP identity).")]
        private static partial void LogSigningUnavailable(ILogger logger);

        /// <summary>
        /// Warns that detached signing of an audit checkpoint failed.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        /// <param name="failure">GPG failure reason that caused signing to fail.</param>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Audit anchor signing failed: {Failure}.")]
        private static partial void LogSigningFailed(ILogger logger, GpgFailureReason failure);

        /// <summary>
        /// Warns that a pending anchor document could not be read or published.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        /// <param name="exception">Exception that prevented publishing.</param>
        /// <param name="path">Path of the pending anchor document.</param>
        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Audit anchor publish failed for {Path}.")]
        private static partial void LogPublishFailed(ILogger logger, Exception exception, string path);

        /// <summary>
        /// Warns that the remote anchor endpoint rejected a checkpoint.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        /// <param name="statusCode">HTTP status code returned by the endpoint.</param>
        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Warning,
            Message = "Audit anchor endpoint rejected the checkpoint with HTTP {StatusCode}.")]
        private static partial void LogRemoteRejected(ILogger logger, int statusCode);

        /// <summary>
        /// Warns that one iteration of the anchor loop failed.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        /// <param name="exception">Exception raised by the failed iteration.</param>
        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Warning,
            Message = "Audit anchor loop failed.")]
        private static partial void LogLoopFailed(ILogger logger, Exception exception);
    }
}
