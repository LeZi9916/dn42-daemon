using System.Text.RegularExpressions;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Verifies that the repository follows the file-scoped namespace convention.
/// </summary>
public sealed partial class NamespaceConventionTests
{
    /// <summary>
    /// Ensures no C# source file declares a block-scoped namespace.
    /// </summary>
    [Fact]
    public void AllCSharpFilesUseFileScopedNamespaces()
    {
        var root = FindRepositoryRoot();
        Assert.NotNull(root);

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root!, "*.cs", SearchOption.AllDirectories))
        {
            var normalized = file.Replace('\\', '/');
            if (IsBuildOutput(normalized))
            {
                continue;
            }

            foreach (var line in File.ReadLines(file))
            {
                if (BlockNamespace().IsMatch(line))
                {
                    offenders.Add(normalized);
                    break;
                }
            }
        }

        Assert.Empty(offenders);
    }

    /// <summary>
    /// Locates the repository root by walking up from the test assembly directory.
    /// </summary>
    /// <returns>The repository root, or <see langword="null"/> when it cannot be found.</returns>
    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Dn42Daemon.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }

    /// <summary>
    /// Determines whether a path points to generated build output.
    /// </summary>
    /// <param name="path">The normalized file path.</param>
    /// <returns><see langword="true"/> when the path is build output; otherwise <see langword="false"/>.</returns>
    private static bool IsBuildOutput(string path)
    {
        return path.Contains("/bin/")
               || path.Contains("/obj/")
               || path.Contains("/artifacts/")
               || path.Contains("/.tmp-");
    }

    /// <summary>
    /// Matches a block-scoped namespace declaration.
    /// </summary>
    /// <returns>The compiled regular expression.</returns>
    [GeneratedRegex(@"^\s*namespace\s+[\w.]+\s*\{")]
    private static partial Regex BlockNamespace();
}
