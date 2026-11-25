using Dn42Daemon.Core.Process;
using System.Text;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Bird validation result.
    /// </summary>
    public sealed class BirdValidationResult
    {
        /// <summary>
        /// Gets or initializes the success.
        /// </summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets or initializes the exit code.
        /// </summary>
        public int ExitCode { get; init; }

        /// <summary>
        /// Gets or initializes the standard output.
        /// </summary>
        public string StandardOutput { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the standard error.
        /// </summary>
        public string StandardError { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the timed out.
        /// </summary>
        public bool TimedOut { get; init; }
    }

    /// <summary>
    /// Represents the Bird config validator.
    /// </summary>
    public sealed class BirdConfigValidator
    {
        /// <summary>
        /// Stores the  process runner.
        /// </summary>
        private readonly IProcessRunner _processRunner;
        /// <summary>
        /// Stores the  bird binary.
        /// </summary>
        private readonly string _birdBinary;
        /// <summary>
        /// Stores the  timeout.
        /// </summary>
        private readonly TimeSpan _timeout;

        /// <summary>
        /// Initializes a new instance of the BirdConfigValidator class.
        /// </summary>
        /// <param name="processRunner">The process runner.</param>
        /// <param name="birdBinary">The bird binary.</param>
        /// <param name="timeout">The timeout.</param>
        public BirdConfigValidator(IProcessRunner processRunner, string birdBinary, TimeSpan timeout)
        {
            _processRunner = processRunner;
            _birdBinary = birdBinary;
            _timeout = timeout;
        }

        /// <summary>
        /// Validates the bird config validator.
        /// </summary>
        /// <param name="generate">The generate.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Performs the rewrite root operation.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="root">The root.</param>
        /// <returns>The result of the operation.</returns>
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
