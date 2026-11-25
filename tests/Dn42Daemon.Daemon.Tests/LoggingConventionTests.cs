using System.Reflection;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Verifies that daemon logging follows the required levels, unique event identifiers and
    /// safe message templates, and that debug logging is emitted for routine operations.
    /// </summary>
    public sealed class LoggingConventionTests
    {
        /// <summary>
        /// Ensures event identifiers are unique within each declaring type so log entries can be located.
        /// </summary>
        [Fact]
        public void LoggerDefinitionsUseUniqueEventIdsPerDeclaringType()
        {
            var definitions = GetLoggerDefinitions();
            foreach (var typeGroup in definitions.GroupBy(static definition => definition.DeclaringType))
            {
                var duplicates = typeGroup
                    .GroupBy(static definition => definition.Attribute.EventId)
                    .Where(static group => group.Count() > 1)
                    .Select(static group => group.Key)
                    .ToArray();
                Assert.Empty(duplicates);
            }
        }

        /// <summary>
        /// Ensures all four required log levels are represented by the source-generated log definitions.
        /// </summary>
        [Fact]
        public void LoggerDefinitionsCoverAllRequiredLevels()
        {
            var levels = GetLoggerDefinitions()
                .Select(static definition => definition.Attribute.Level)
                .ToHashSet();
            Assert.Contains(LogLevel.Debug, levels);
            Assert.Contains(LogLevel.Information, levels);
            Assert.Contains(LogLevel.Warning, levels);
            Assert.Contains(LogLevel.Error, levels);
        }

        /// <summary>
        /// Ensures log templates and their parameters never refer to secret values such as passwords,
        /// private keys or tokens.
        /// </summary>
        [Fact]
        public void LogMessagesDoNotExposeSensitiveValues()
        {
            var forbiddenTerms = new[] { "password", "passphrase", "privatekey", "private_key", "token", "secretvalue" };
            foreach (var definition in GetLoggerDefinitions())
            {
                var parameterNames = string.Join(
                    " ",
                    definition.Method.GetParameters().Select(static parameter => parameter.Name));
                var text = definition.Attribute.Message + " " + parameterNames;
                foreach (var term in forbiddenTerms)
                {
                    Assert.DoesNotContain(term, text, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        /// <summary>
        /// Ensures a routine reconcile cycle that makes no repairs emits a debug-level entry.
        /// </summary>
        /// <returns>A task that completes when the assertion has finished.</returns>
        [Fact]
        public async Task ReconcileWithoutStateEmitsDebugLogAsync()
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "dn42-logging-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var configuration = CreateConfiguration(root);
                var store = new StateStore(root);
                var logger = new CapturingLogger<ReconcileService>();
                var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    new NoopProcessRunner(),
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);
                var service = new ReconcileService(coordinator, configuration, logger);

                await service.RunOnceAsync(TestContext.Current.CancellationToken);

                Assert.Contains(
                    logger.Entries,
                    static entry => entry.Level == LogLevel.Debug
                                    && entry.Message.Contains("without repairs", StringComparison.Ordinal));
                await service.DisposeAsync();
                await coordinator.DisposeAsync();
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Creates the source-generated logger definitions declared in the daemon assembly.
        /// </summary>
        /// <returns>The discovered logger definitions.</returns>
        private static List<(Type DeclaringType, LoggerMessageAttribute Attribute, MethodInfo Method)> GetLoggerDefinitions()
        {
            var definitions = new List<(Type, LoggerMessageAttribute, MethodInfo)>();
            foreach (var type in typeof(ApplyCoordinator).Assembly.GetTypes())
            {
                var bindingFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                                   | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                foreach (var method in type.GetMethods(bindingFlags))
                {
                    var attribute = method.GetCustomAttribute<LoggerMessageAttribute>();
                    if (attribute is not null)
                    {
                        definitions.Add((type, attribute, method));
                    }
                }
            }

            return definitions;
        }

        /// <summary>
        /// Creates a minimal daemon configuration for the logging tests.
        /// </summary>
        /// <param name="root">The temporary storage root.</param>
        /// <returns>The created configuration.</returns>
        private static DaemonConfiguration CreateConfiguration(string root)
        {
            return new DaemonConfiguration
            {
                NodeName = "cn1",
                Storage = new StorageOptions
                {
                    Root = root,
                    RuntimeDirectory = Path.Combine(root, "run")
                },
                Bird = new BirdOptions
                {
                    Enabled = false,
                    Root = Path.Combine(root, "bird")
                },
                Network = new NetworkOptions
                {
                    Backend = "runtime",
                    CommitConfirmSeconds = 120
                }
            };
        }

        /// <summary>
        /// Represents a captured log entry for assertions.
        /// </summary>
        private sealed class CapturedEntry
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="CapturedEntry"/> class.
            /// </summary>
            /// <param name="level">The level of the entry.</param>
            /// <param name="eventId">The event identifier of the entry.</param>
            /// <param name="message">The rendered message of the entry.</param>
            public CapturedEntry(LogLevel level, EventId eventId, string message)
            {
                Level = level;
                EventId = eventId;
                Message = message;
            }

            /// <summary>
            /// Gets the level of the entry.
            /// </summary>
            public LogLevel Level { get; }

            /// <summary>
            /// Gets the event identifier of the entry.
            /// </summary>
            public EventId EventId { get; }

            /// <summary>
            /// Gets the rendered message of the entry.
            /// </summary>
            public string Message { get; }
        }

        /// <summary>
        /// Captures log entries so tests can assert on the emitted level and message.
        /// </summary>
        /// <typeparam name="T">The logger category type.</typeparam>
        private sealed class CapturingLogger<T> : ILogger<T>
        {
            /// <summary>
            /// Gets the captured log entries.
            /// </summary>
            public List<CapturedEntry> Entries { get; } = [];

            /// <inheritdoc />
            /// <param name="state">The state.</param>
            /// <returns>The computed result.</returns>
            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull
            {
                return NullScope.Instance;
            }

            /// <inheritdoc />
            /// <param name="logLevel">The log level.</param>
            /// <returns>True if the condition is satisfied; otherwise, false.</returns>
            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            /// <inheritdoc />
            /// <param name="logLevel">The log level.</param>
            /// <param name="eventId">The event id.</param>
            /// <param name="state">The state.</param>
            /// <param name="exception">The exception.</param>
            /// <param name="formatter">The formatter.</param>
            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                Entries.Add(new CapturedEntry(logLevel, eventId, formatter(state, exception)));
            }

            /// <summary>
            /// Provides the null scope implementation used by tests.
            /// </summary>
            private sealed class NullScope : IDisposable
            {
                /// <summary>
                /// Stores the Instance value used by tests.
                /// </summary>
                public static readonly NullScope Instance = new();

                /// <summary>
                /// Releases the resources used by the object.
                /// </summary>
                public void Dispose()
                {
                }
            }
        }

        /// <summary>
        /// A process runner that performs no external process execution for logging tests.
        /// </summary>
        private sealed class NoopProcessRunner : IProcessRunner
        {
            /// <inheritdoc />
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
                return Task.FromResult(new ProcessResult { ExitCode = 0 });
            }
        }
    }
}
