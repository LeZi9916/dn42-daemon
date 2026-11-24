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
