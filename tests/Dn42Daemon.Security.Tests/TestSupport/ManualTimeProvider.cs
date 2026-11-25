namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Deterministic <see cref="TimeProvider"/> for session lifetime tests.
    /// </summary>
    public sealed class ManualTimeProvider : TimeProvider
    {
        /// <summary>
        /// Stores the _now value used by tests.
        /// </summary>
        private DateTimeOffset _now;

        /// <summary>
        /// Initializes a new instance of the ManualTimeProvider class.
        /// </summary>
        /// <param name="start">The start.</param>
        public ManualTimeProvider(DateTimeOffset start)
        {
            _now = start;
        }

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
            _now = _now.Add(delta);
        }

        /// <summary>
        /// Performs set.
        /// </summary>
        /// <param name="value">The value.</param>
        public void Set(DateTimeOffset value)
        {
            _now = value;
        }
    }
}
