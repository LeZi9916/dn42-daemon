using Dn42Daemon.Daemon.Security;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Contains unit tests for auth failure lockout.
    /// </summary>
    public sealed class AuthFailureLockoutTests
    {
        /// <summary>
        /// Repeated failures lock identity across instances.
        /// </summary>
        [Fact]
        public void RepeatedFailuresLockIdentityAcrossInstances()
        {
            var directory = Path.Combine(Path.GetTempPath(), "dn42-lockout-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "lockout.tsv");
            try
            {
                var first = new AuthFailureLockout(path);
                var second = new AuthFailureLockout(path);
                for (var i = 0; i < 5; i++)
                {
                    first.RecordFailure("identity:test");
                }

                Assert.True(second.IsLocked("identity:test", out var lockedUntil));
                Assert.True(lockedUntil > DateTimeOffset.UtcNow);
                second.RecordSuccess("identity:test");
                Assert.False(first.IsLocked("identity:test", out _));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
