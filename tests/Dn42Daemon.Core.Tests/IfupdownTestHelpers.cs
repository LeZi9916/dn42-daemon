using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Provides the ifupdown process call implementation used by tests.
    /// </summary>
    public sealed class IfupdownProcessCall
    {
        /// <summary>
        /// Gets or sets the file name.
        /// </summary>
        public required string FileName { get; init; }

        /// <summary>
        /// Gets or sets the arguments.
        /// </summary>
        public required IReadOnlyList<string> Arguments { get; init; }

        /// <summary>
        /// Gets the display.
        /// </summary>
        public string Display => FileName + " " + string.Join(' ', Arguments);
    }

    /// <summary>
    /// Provides the ifupdown scripted process runner implementation used by tests.
    /// </summary>
    public sealed class IfupdownScriptedProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Stores the _handler value used by tests.
        /// </summary>
        private readonly Func<IfupdownProcessCall, ProcessResult> _handler;

        /// <summary>
        /// Initializes a new instance of the IfupdownScriptedProcessRunner class.
        /// </summary>
        /// <param name="handler">The handler.</param>
        public IfupdownScriptedProcessRunner(Func<IfupdownProcessCall, ProcessResult>? handler = null)
        {
            _handler = handler ?? (static _ => Ok());
        }

        /// <summary>
        /// Gets the calls.
        /// </summary>
        public List<IfupdownProcessCall> Calls { get; } = [];

        /// <summary>
        /// Performs ok.
        /// </summary>
        /// <param name="output">The output.</param>
        /// <returns>The computed result.</returns>
        public static ProcessResult Ok(string output = "")
        {
            return new ProcessResult { ExitCode = 0, StandardOutput = output };
        }

        /// <summary>
        /// Performs error.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="exitCode">The exit code.</param>
        /// <returns>The computed result.</returns>
        public static ProcessResult Error(string message, int exitCode = 1)
        {
            return new ProcessResult { ExitCode = exitCode, StandardError = message };
        }

        /// <summary>
        /// Performs run async.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            var call = new IfupdownProcessCall
            {
                FileName = fileName,
                Arguments = [.. arguments]
            };

            Calls.Add(call);
            return Task.FromResult(_handler(call));
        }

        /// <summary>
        /// Performs calls for.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <returns>The resulting collection.</returns>
        public IReadOnlyList<IfupdownProcessCall> CallsFor(string fileName)
        {
            return Calls.Where(call => string.Equals(call.FileName, fileName, StringComparison.Ordinal)).ToList();
        }
    }

    /// <summary>
    /// Provides the ifupdown test environment implementation used by tests.
    /// </summary>
    public sealed class IfupdownTestEnvironment : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the IfupdownTestEnvironment class.
        /// </summary>
        public IfupdownTestEnvironment()
        {
            Root = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "dn42-ifupdown-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            InterfacesDirectory = System.IO.Path.Combine(Root, "interfaces.d");
            IfUpDownDirectory = System.IO.Path.Combine(Root, "if-up.d");
            InterfacesFile = System.IO.Path.Combine(Root, "interfaces");
        }

        /// <summary>
        /// Gets the root.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// Gets the interfaces directory.
        /// </summary>
        public string InterfacesDirectory { get; }

        /// <summary>
        /// Gets the if up down directory.
        /// </summary>
        public string IfUpDownDirectory { get; }

        /// <summary>
        /// Gets the interfaces file.
        /// </summary>
        public string InterfacesFile { get; }

        /// <summary>
        /// Gets the extras path.
        /// </summary>
        public string ExtrasPath => System.IO.Path.Combine(IfUpDownDirectory, "dn42-extras");

        /// <summary>
        /// Gets the options.
        /// </summary>
        public IfupdownOptions Options => new()
        {
            InterfacesDirectory = InterfacesDirectory,
            IfUpDownDirectory = IfUpDownDirectory,
            InterfacesFile = InterfacesFile
        };

        /// <summary>
        /// Gets stanza path.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The resulting string.</returns>
        public string GetStanzaPath(string name)
        {
            return System.IO.Path.Combine(InterfacesDirectory, "dn42-" + name);
        }

        /// <summary>
        /// Performs write interfaces file.
        /// </summary>
        /// <param name="content">The content.</param>
        public void WriteInterfacesFile(string content)
        {
            File.WriteAllText(InterfacesFile, content);
        }

        /// <summary>
        /// Performs write file.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="content">The content.</param>
        public void WriteFile(string path, string content)
        {
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content);
        }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
