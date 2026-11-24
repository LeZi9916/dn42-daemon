using Dn42Daemon.Daemon.Security;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    public sealed class RateLimiterTests
    {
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

        private sealed class FakeTimeProvider : TimeProvider
        {
            private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

            public override DateTimeOffset GetUtcNow()
            {
                return _now;
            }

            public void Advance(TimeSpan delta)
            {
                _now += delta;
            }
        }
    }
}
