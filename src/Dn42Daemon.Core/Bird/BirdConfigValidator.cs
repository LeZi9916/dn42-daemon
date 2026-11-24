using Dn42Daemon.Core.Process;
using System.Text;

namespace Dn42Daemon.Core.Bird
{
    public sealed class BirdValidationResult
    {
        public bool Success { get; init; }

        public int ExitCode { get; init; }

        public string StandardOutput { get; init; } = string.Empty;

        public string StandardError { get; init; } = string.Empty;

        public bool TimedOut { get; init; }
    }

    public sealed class BirdConfigValidator
    {
        private readonly IProcessRunner _processRunner;
        private readonly string _birdBinary;
        private readonly TimeSpan _timeout;

        public BirdConfigValidator(IProcessRunner processRunner, string birdBinary, TimeSpan timeout)
        {
            _processRunner = processRunner;
            _birdBinary = birdBinary;
            _timeout = timeout;
        }

        public async Task<BirdValidationResult> ValidateAsync(
            Func<string, BirdGeneratedConfig> generate,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(generate);

            var root = Path.Combine(Path.GetTempPath(), "dn42-daemon-validate", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            try
            {
                var generated = generate(root);
                foreach (var pair in generated.Files)
                {
                    var target = BirdConfigPaths.ToAbsolutePath(root, pair.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var content = RewriteRoot(pair.Value, root);
                    await File.WriteAllBytesAsync(target, content, cancellationToken).ConfigureAwait(false);
                }

                var result = await _processRunner.RunAsync(
                    _birdBinary,
                    ["-p", "-c", Path.Combine(root, "bird.conf")],
                    _timeout,
                    root,
                    cancellationToken).ConfigureAwait(false);

                return new BirdValidationResult
                {
                    Success = result.ExitCode == 0 && !result.TimedOut,
                    ExitCode = result.ExitCode,
                    StandardOutput = result.StandardOutput,
                    StandardError = result.StandardError,
                    TimedOut = result.TimedOut
                };
            }
            finally
            {
                try
                {
                    Directory.Delete(root, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        private static byte[] RewriteRoot(byte[] content, string root)
        {
            try
            {
                var text = Encoding.UTF8.GetString(content);
                if (!text.Contains("/etc/bird", StringComparison.Ordinal))
                {
                    return content;
                }

                text = text.Replace("/etc/bird", root, StringComparison.Ordinal);
                return Encoding.UTF8.GetBytes(text);
            }
            catch (DecoderFallbackException)
            {
                return content;
            }
        }
    }
}
