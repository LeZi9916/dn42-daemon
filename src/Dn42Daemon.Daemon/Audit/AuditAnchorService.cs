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
    public sealed partial class AuditAnchorService : IAsyncDisposable
    {
        private readonly DaemonConfiguration _configuration;
        private readonly DaemonIdentity _identity;
        private readonly AuditLog _audit;
        private readonly IGpgService? _gpg;
        private readonly ILogger<AuditAnchorService> _logger;
        private readonly TimeProvider _time;
        private readonly HttpClient _http;
        private readonly bool _ownsHttpClient;
        private readonly string _anchorDirectory;
        private readonly CancellationTokenSource _cts = new();
        private Task? _loop;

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

        public void Start()
        {
            if (!_configuration.AuditAnchor.Enabled)
            {
                return;
            }

            _loop ??= RunAsync(_cts.Token);
        }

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

        private static System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }

        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Audit anchor signing is unavailable (no node PGP identity).")]
        private static partial void LogSigningUnavailable(ILogger logger);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Audit anchor signing failed: {Failure}.")]
        private static partial void LogSigningFailed(ILogger logger, GpgFailureReason failure);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Audit anchor publish failed for {Path}.")]
        private static partial void LogPublishFailed(ILogger logger, Exception exception, string path);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Warning,
            Message = "Audit anchor endpoint rejected the checkpoint with HTTP {StatusCode}.")]
        private static partial void LogRemoteRejected(ILogger logger, int statusCode);

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Warning,
            Message = "Audit anchor loop failed.")]
        private static partial void LogLoopFailed(ILogger logger, Exception exception);
    }
}
