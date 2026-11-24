using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Networking
{
    internal static class ProcessOutput
    {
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
