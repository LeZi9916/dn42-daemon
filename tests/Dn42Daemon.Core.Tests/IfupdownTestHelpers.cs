using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Tests
{
    public sealed class IfupdownProcessCall
    {
        public required string FileName { get; init; }

        public required IReadOnlyList<string> Arguments { get; init; }

        public string Display => FileName + " " + string.Join(' ', Arguments);
    }

    public sealed class IfupdownScriptedProcessRunner : IProcessRunner
    {
        private readonly Func<IfupdownProcessCall, ProcessResult> _handler;

        public IfupdownScriptedProcessRunner(Func<IfupdownProcessCall, ProcessResult>? handler = null)
        {
            _handler = handler ?? (static _ => Ok());
        }

        public List<IfupdownProcessCall> Calls { get; } = [];

        public static ProcessResult Ok(string output = "")
        {
            return new ProcessResult { ExitCode = 0, StandardOutput = output };
        }

        public static ProcessResult Error(string message, int exitCode = 1)
        {
            return new ProcessResult { ExitCode = exitCode, StandardError = message };
        }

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

        public IReadOnlyList<IfupdownProcessCall> CallsFor(string fileName)
        {
            return Calls.Where(call => string.Equals(call.FileName, fileName, StringComparison.Ordinal)).ToList();
        }
    }

    public sealed class IfupdownTestEnvironment : IDisposable
    {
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

        public string Root { get; }

        public string InterfacesDirectory { get; }

        public string IfUpDownDirectory { get; }

        public string InterfacesFile { get; }

        public string ExtrasPath => System.IO.Path.Combine(IfUpDownDirectory, "dn42-extras");

        public IfupdownOptions Options => new()
        {
            InterfacesDirectory = InterfacesDirectory,
            IfUpDownDirectory = IfUpDownDirectory,
            InterfacesFile = InterfacesFile
        };

        public string GetStanzaPath(string name)
        {
            return System.IO.Path.Combine(InterfacesDirectory, "dn42-" + name);
        }

        public void WriteInterfacesFile(string content)
        {
            File.WriteAllText(InterfacesFile, content);
        }

        public void WriteFile(string path, string content)
        {
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content);
        }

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
