using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Verifies that the vendored SSH.NET patch stays applicable on every checkout, because a patch
/// that cannot be applied breaks the build before any daemon code is compiled.
/// </summary>
public sealed class VendoredSshNetPatchTests
{
    /// <summary>
    /// Ensures the receive-limits patch only uses LF line endings. The pinned SSH.NET sources are
    /// extracted from a ZIP archive with LF endings and are patched outside a Git repository, so
    /// <c>git apply</c> compares patch lines byte for byte and rejects carriage returns.
    /// </summary>
    [Fact]
    public void ReceiveLimitsPatchUsesLfLineEndings()
    {
        var patchPath = Path.Combine(GetRepositoryRoot(), "vendor", "sshnet", "receive-limits.patch");
        Assert.True(File.Exists(patchPath), $"The vendored SSH.NET patch was not found at '{patchPath}'.");

        var bytes = File.ReadAllBytes(patchPath);

        Assert.DoesNotContain((byte)'\r', bytes);
    }

    /// <summary>
    /// Ensures patch files are pinned to LF so that a Windows checkout with <c>core.autocrlf=true</c>
    /// cannot reintroduce CRLF line endings in the vendored patch.
    /// </summary>
    [Fact]
    public void GitAttributesPinPatchFilesToLf()
    {
        var attributesPath = Path.Combine(GetRepositoryRoot(), ".gitattributes");
        Assert.True(File.Exists(attributesPath), $"'.gitattributes' was not found at '{attributesPath}'.");

        var rules = File.ReadAllLines(attributesPath);

        Assert.Contains("*.patch text eol=lf", rules);
    }

    /// <summary>
    /// Locates the repository root that contains the vendored patch used by the daemon build.
    /// </summary>
    /// <returns>The absolute path of the repository root.</returns>
    /// <exception cref="InvalidOperationException">No directory containing 'Dn42Daemon.sln' was found.</exception>
    private static string GetRepositoryRoot()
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

        throw new InvalidOperationException("The repository root containing 'Dn42Daemon.sln' could not be located.");
    }
}
