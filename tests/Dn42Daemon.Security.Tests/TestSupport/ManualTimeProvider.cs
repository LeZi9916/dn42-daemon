namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Deterministic <see cref="TimeProvider"/> for session lifetime tests.
    /// </summary>
    public sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset start)
        {
            _now = start;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _now;
        }

        public void Advance(TimeSpan delta)
        {
            _now = _now.Add(delta);
        }

        public void Set(DateTimeOffset value)
        {
            _now = value;
        }
    }
}
