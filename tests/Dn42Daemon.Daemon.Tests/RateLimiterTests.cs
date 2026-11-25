using Dn42Daemon.Daemon.Security;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Contains unit tests for rate limiter.
    /// </summary>
    public sealed class RateLimiterTests
    {
        /// <summary>
        /// Rejects after limit and recovers after window.
        /// </summary>
        [Fact]
        public void RejectsAfterLimitAndRecoversAfterWindow()
        {
            var time = new FakeTimeProvider();
            var limiter = new RateLimiter(time);
            Assert.True(limiter.TryAcquire("client", 2, TimeSpan.FromSeconds(10), out _));
            Assert.True(limiter.TryAcquire("client", 2, TimeSpan.FromSeconds(10), out _));
            Assert.False(limiter.TryAcquire("client", 2, TimeSpan.FromSeconds(10), out var retryAfter));
            Assert.True(retryAfter > TimeSpan.Zero);

            time.Advance(TimeSpan.FromSeconds(10));
            Assert.True(limiter.TryAcquire("client", 2, TimeSpan.FromSeconds(10), out _));
        }

        /// <summary>
        /// File backed limiter is shared across instances.
        /// </summary>
        [Fact]
        public void FileBackedLimiterIsSharedAcrossInstances()
        {
            var directory = Path.Combine(Path.GetTempPath(), "dn42-rate-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "rate.tsv");
            try
            {
                var first = new RateLimiter(path);
                var second = new RateLimiter(path);
                Assert.True(first.TryAcquire("client", 1, TimeSpan.FromMinutes(1), out _));
                Assert.False(second.TryAcquire("client", 1, TimeSpan.FromMinutes(1), out var retryAfter));
                Assert.True(retryAfter > TimeSpan.Zero);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        /// <summary>
        /// Provides the fake time provider implementation used by tests.
        /// </summary>
        private sealed class FakeTimeProvider : TimeProvider
        {
            /// <summary>
            /// Stores the _now value used by tests.
            /// </summary>
            private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

            /// <summary>
            /// Gets the current coordinated universal time.
            /// </summary>
            /// <returns>The computed result.</returns>
            public override DateTimeOffset GetUtcNow()
            {
                return _now;
            }

            /// <summary>
            /// Performs advance.
            /// </summary>
            /// <param name="delta">The delta.</param>
            public void Advance(TimeSpan delta)
            {
                _now += delta;
            }
        }
    }
}
