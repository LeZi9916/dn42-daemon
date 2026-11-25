using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Provides helper methods for process output.
    /// </summary>
    internal static class ProcessOutput
    {
        /// <summary>
        /// Performs the describe operation.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static string Describe(ProcessResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            var error = result.StandardError.Trim();
            if (error.Length > 0)
            {
                return error;
            }

            var output = result.StandardOutput.Trim();
            if (output.Length > 0)
            {
                return output;
            }

            return result.TimedOut ? "command timed out" : "no output";
        }
    }
}
