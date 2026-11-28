using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Bird;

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

    /// <summary>Stores the node runtime directory visible to the system service manager.</summary>
    private readonly string _runtimeDirectory;

    /// <summary>Indicates whether the validator uses transient systemd services.</summary>
    private readonly bool _useSystemd;

    /// <summary>
    /// Initializes a new instance of the BirdConfigValidator class.
    /// </summary>
    /// <param name="processRunner">The process runner.</param>
    /// <param name="birdBinary">The bird binary.</param>
    /// <param name="timeout">The timeout.</param>
    /// <param name="runtimeDirectory">Optional host-visible runtime directory for staged validation files.</param>
    public BirdConfigValidator(IProcessRunner processRunner, string birdBinary, TimeSpan timeout, string? runtimeDirectory = null)
        : this(processRunner, birdBinary, timeout, runtimeDirectory, UsesSystemd)
    {
    }

    /// <summary>Creates a validator with a specified sandbox backend.</summary>
    /// <param name="processRunner">The runner for sandbox and dependency commands.</param>
    /// <param name="birdBinary">The trusted absolute path to the BIRD executable.</param>
    /// <param name="timeout">The maximum time for the validation command.</param>
    /// <param name="runtimeDirectory">The directory for private validation inputs.</param>
    /// <param name="useSystemd">Whether to use a transient systemd service.</param>
    internal BirdConfigValidator(
        IProcessRunner processRunner, string birdBinary, TimeSpan timeout, string? runtimeDirectory, bool useSystemd)
    {
        _processRunner = processRunner;
        _birdBinary = birdBinary;
        _timeout = timeout;
        _runtimeDirectory = Path.GetFullPath(runtimeDirectory ?? Path.GetTempPath());
        _useSystemd = useSystemd;
    }

    /// <summary>Gets whether the host uses systemd for BIRD validation.</summary>
    public static bool UsesSystemd => !OperatingSystem.IsLinux() || Directory.Exists("/run/systemd/system");

    /// <summary>Validates the exact bytes that will be installed, in a separate read-only sandbox.</summary>
    /// <param name="candidate">Prepared configuration bytes, including captured node includes.</param>
    /// <param name="birdRoot">The absolute configuration root referenced by the candidate.</param>
    /// <param name="cancellationToken">Token that cancels the validation and stops its worker.</param>
    /// <returns>The bounded BIRD validation diagnostics.</returns>
    /// <exception cref="BirdConfigurationException">The runtime or candidate cannot be isolated.</exception>
    /// <exception cref="OperationCanceledException">Validation was canceled.</exception>
    public async Task<BirdValidationResult> ValidateAsync(
        BirdGeneratedConfig candidate,
        string birdRoot,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        cancellationToken.ThrowIfCancellationRequested();

        var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(birdRoot));
        if (destination == "/" || !IsBindablePath(destination) || !IsBindablePath(_birdBinary))
        {
            throw new BirdConfigurationException("BIRD validation requires absolute, isolatable host and executable paths.");
        }

        var dependencies = await GetRuntimeFilesAsync(cancellationToken).ConfigureAwait(false);
        if (dependencies.Any(path => path == destination || path.StartsWith(destination + "/", StringComparison.Ordinal)))
        {
            throw new BirdConfigurationException("The BIRD configuration root must not contain the validator executable or its libraries.");
        }

        var work = Path.Combine(_runtimeDirectory, "bird-validation");
        ProtectedBirdFiles.VerifyDirectory(work, allowMissing: true);
        CreatePrivateDirectory(work);
        var id = Guid.NewGuid().ToString("N");
        var sandbox = Path.Combine(work, id);
        var image = Path.Combine(sandbox, "root");
        var volume = Path.GetPathRoot(destination)!;
        var input = Path.Combine(image, destination[volume.Length..]);
        if (!IsBindablePath(image))
        {
            throw new BirdConfigurationException("The BIRD validation staging path cannot be bound safely.");
        }

        CreatePrivateDirectory(sandbox);
        try
        {
            Directory.CreateDirectory(image);
            SetSandboxInputMode(image, isDirectory: true);
            var stagedDirectories = new HashSet<string>(StringComparer.Ordinal) { image };
            MakeReadableDirectories(input, stagedDirectories);
            foreach (var (path, content) in candidate.Files)
            {
                var target = BirdConfigPaths.ToAbsolutePath(input, path);
                MakeReadableDirectories(Path.GetDirectoryName(target)!, stagedDirectories);
                await File.WriteAllBytesAsync(target, content, cancellationToken).ConfigureAwait(false);
                SetSandboxInputMode(target, isDirectory: false);
            }

            var config = BirdConfigPaths.ToAbsolutePath(destination, candidate.ConfigFile);
            var result = _useSystemd
                ? await RunSystemdAsync(image, destination, config, dependencies, id, cancellationToken).ConfigureAwait(false)
                : await RunBubblewrapAsync(input, destination, config, dependencies, cancellationToken).ConfigureAwait(false);

            var success = result.ExitCode == 0 && !result.TimedOut;
            var error = LimitDiagnostic(result.StandardError);
            if (!success && string.IsNullOrWhiteSpace(error) && string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                error = _useSystemd
                    ? "Isolated BIRD validation failed. Inspect the systemd journal for dn42-bird-validate-" + id + ".service."
                    : "Isolated BIRD validation failed. Check the Bubblewrap and kernel namespace configuration.";
            }

            return new BirdValidationResult
            {
                Success = success,
                ExitCode = result.ExitCode,
                StandardOutput = LimitDiagnostic(result.StandardOutput),
                StandardError = error,
                TimedOut = result.TimedOut
            };
        }
        finally
        {
            DeleteTemporaryDirectory(sandbox);
        }
    }

    /// <summary>Runs BIRD in a transient systemd service.</summary>
    /// <param name="image">The staged root of the worker.</param>
    /// <param name="destination">The BIRD configuration directory inside the worker.</param>
    /// <param name="config">The configuration pathname inside the worker.</param>
    /// <param name="dependencies">The executable and libraries to bind read-only.</param>
    /// <param name="id">The unique suffix of the transient unit.</param>
    /// <param name="cancellationToken">The token that cancels validation.</param>
    /// <returns>A task returning the worker output and status.</returns>
    /// <exception cref="OperationCanceledException">Validation was canceled.</exception>
    private async Task<ProcessResult> RunSystemdAsync(
        string image, string destination, string config, IReadOnlyList<string> dependencies, string id,
        CancellationToken cancellationToken)
    {
        var unit = "dn42-bird-validate-" + id + ".service";
        var mounts = dependencies.Select(static path => QuoteMount(path, path));
        var timeout = Math.Max(1, (int)Math.Ceiling(_timeout.TotalSeconds));
        var arguments = new[]
        {
            "--wait", "--pipe", "--collect", "--quiet", "--unit=" + unit,
            "--property=Type=exec", "--property=DynamicUser=yes", "--property=NoNewPrivileges=yes",
            "--property=PrivateNetwork=yes", "--property=RestrictAddressFamilies=AF_UNIX",
            "--property=CapabilityBoundingSet=", "--property=UMask=0077", "--property=DevicePolicy=closed",
            "--property=MemoryMax=256M", "--property=TasksMax=16", "--property=TimeoutStopSec=2s",
            "--property=RuntimeMaxSec=" + timeout.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s",
            "--property=RootDirectory=" + image, "--property=WorkingDirectory=" + destination,
            "--property=ProtectSystem=strict", "--property=MountAPIVFS=no",
            "--property=BindReadOnlyPaths=" + string.Join(' ', mounts),
            "--", _birdBinary, "-p", "-c", config
        };
        try
        {
            var result = await _processRunner.RunAsync(
                "/usr/bin/systemd-run", arguments, _timeout + TimeSpan.FromSeconds(5), null, cancellationToken)
                .ConfigureAwait(false);
            if (result.TimedOut)
            {
                await StopValidationAsync(unit).ConfigureAwait(false);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            await StopValidationAsync(unit).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Runs BIRD in a Bubblewrap namespace with only captured inputs and runtime files mounted.</summary>
    /// <param name="input">The staged configuration tree on the host.</param>
    /// <param name="destination">The BIRD configuration directory inside the worker.</param>
    /// <param name="config">The configuration pathname inside the worker.</param>
    /// <param name="dependencies">The executable and libraries to bind read-only.</param>
    /// <param name="cancellationToken">The token that cancels validation and terminates the sandbox.</param>
    /// <returns>A task returning the worker output and status.</returns>
    /// <exception cref="BirdConfigurationException">The sandbox launcher could not start.</exception>
    /// <exception cref="OperationCanceledException">Validation was canceled.</exception>
    private async Task<ProcessResult> RunBubblewrapAsync(
        string input, string destination, string config, IReadOnlyList<string> dependencies,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "--as=268435456", "--nofile=64", "--core=0", "--fsize=0", "--", "/usr/bin/bwrap",
            "--unshare-all", "--unshare-user", "--disable-userns", "--uid", "65534", "--gid", "65534",
            "--cap-drop", "ALL", "--clearenv", "--die-with-parent", "--new-session", "--as-pid-1",
            "--ro-bind", input, destination
        };
        foreach (var path in dependencies)
        {
            arguments.AddRange(["--ro-bind", path, path]);
        }

        arguments.AddRange(["--remount-ro", "/", "--chdir", destination, "--", _birdBinary, "-p", "-c", config]);
        try
        {
            return await _processRunner.RunAsync("/usr/bin/prlimit", arguments, _timeout, null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            throw new BirdConfigurationException("Cannot launch isolated BIRD validation. Install prlimit and Bubblewrap.");
        }
    }

    /// <summary>Finds the minimal trusted system runtime files needed to execute the configured BIRD binary.</summary>
    /// <param name="cancellationToken">Token passed to the library discovery process.</param>
    /// <returns>Absolute paths to the program and required dynamic loader files.</returns>
    /// <exception cref="BirdConfigurationException">The BIRD runtime is unavailable or cannot be isolated.</exception>
    private async Task<IReadOnlyList<string>> GetRuntimeFilesAsync(CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            "/usr/bin/ldd", ["--", _birdBinary], TimeSpan.FromSeconds(5), null, cancellationToken)
            .ConfigureAwait(false);
        var runtime = new HashSet<string>(StringComparer.Ordinal) { _birdBinary };
        var text = result.StandardOutput + "\n" + result.StandardError;
        if (result.TimedOut || result.OutputTruncated ||
            (result.ExitCode != 0 && !text.Contains("not a dynamic executable", StringComparison.Ordinal)) ||
            text.Contains("=> not found", StringComparison.Ordinal))
        {
            throw new BirdConfigurationException("Cannot resolve the BIRD executable and its shared libraries for isolated validation.");
        }

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            var assignment = line.IndexOf("=>", StringComparison.Ordinal);
            if (assignment >= 0)
            {
                line = line[(assignment + 2)..].TrimStart();
            }

            var address = line.LastIndexOf(" (0x", StringComparison.Ordinal);
            if (address > 0 && line.StartsWith('/'))
            {
                var path = line[..address];
                if (!IsBindablePath(path))
                {
                    throw new BirdConfigurationException("A BIRD shared library path cannot be bound safely.");
                }

                runtime.Add(path);
            }
        }

        return [.. runtime];
    }

    /// <summary>Stops a separate validation unit when its client command has been canceled.</summary>
    /// <param name="unit">The uniquely named unit belonging to this validation.</param>
    /// <returns>A task that completes after systemd processes the stop request.</returns>
    private async Task StopValidationAsync(string unit)
    {
        try
        {
            await _processRunner.RunAsync(
                "/usr/bin/systemctl", ["stop", unit], TimeSpan.FromSeconds(5), null, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            // The separately enforced RuntimeMaxSec still stops this unit.
        }
    }

    /// <summary>Checks a string before passing it as a systemd bind pathname.</summary>
    /// <param name="path">Host or mount destination pathname.</param>
    /// <returns>Whether the path has a safe representation.</returns>
    private static bool IsBindablePath(string path)
    {
        // Windows only runs managed tests of this sequence with a fake process runner.
        // Translate drive and directory syntax before applying the Unix mount-path checks.
        if (OperatingSystem.IsWindows() && Path.IsPathFullyQualified(path))
        {
            var volume = Path.GetPathRoot(path)!;
            path = "/" + path[volume.Length..].Replace('\\', '/');
        }

        return path.StartsWith('/') && path.IndexOfAny([':', '%', '\\', '"', '\'', '\n', '\r', '\0']) < 0;
    }

    /// <summary>Formats one systemd bind pair while preserving spaces.</summary>
    /// <param name="source">Validated host pathname.</param>
    /// <param name="destination">Validated sandbox pathname.</param>
    /// <returns>Quoted source and destination.</returns>
    private static string QuoteMount(string source, string destination)
    {
        return "\"" + source + "\":\"" + destination + "\"";
    }

    /// <summary>Creates a temporary parent directory accessible to the daemon only.</summary>
    /// <param name="path">Absolute work directory.</param>
    private static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            ProtectedBirdFiles.RestrictPermissions(path, null, isDirectory: true);
        }
        else
        {
            Directory.CreateDirectory(path);
        }
    }

    /// <summary>Creates staging directories readable inside the sandbox but hidden by their private host parent.</summary>
    /// <param name="directory">Directory to create.</param>
    /// <param name="prepared">Staged paths already created, including the staged root.</param>
    private static void MakeReadableDirectories(string directory, HashSet<string> prepared)
    {
        if (!prepared.Add(directory))
        {
            return;
        }

        MakeReadableDirectories(Path.GetDirectoryName(directory)!, prepared);
        Directory.CreateDirectory(directory);
        SetSandboxInputMode(directory, isDirectory: true);
    }

    /// <summary>Allows the dynamic validator user to read inputs from the isolated mount.</summary>
    /// <param name="path">Staged file or directory.</param>
    /// <param name="isDirectory">Whether the pathname must be traversable.</param>
    private static void SetSandboxInputMode(string path, bool isDirectory)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var mode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        if (isDirectory)
        {
            mode |= UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        }

        File.SetUnixFileMode(path, mode);
    }

    /// <summary>Bounds the amount of worker diagnostics passed to API callers.</summary>
    /// <param name="diagnostic">Output from the credential-isolated worker.</param>
    /// <returns>At most eight KiB of characters.</returns>
    private static string LimitDiagnostic(string diagnostic)
    {
        return diagnostic[..Math.Min(diagnostic.Length, 8192)];
    }

    /// <summary>Removes a private transient directory after its validation worker has completed.</summary>
    /// <param name="path">Directory created for the request.</param>
    private static void DeleteTemporaryDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
