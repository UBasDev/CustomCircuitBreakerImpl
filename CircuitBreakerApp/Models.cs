using Polly;

namespace CircuitBreakerApp
{
    public class UsersPolicyHolder
    {
        public IAsyncPolicy Policy { get; set; }

        public UsersPolicyHolder(IAsyncPolicy policy) => Policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public class RolesPolicyHolder
    {
        public IAsyncPolicy Policy { get; set; }

        public RolesPolicyHolder(IAsyncPolicy policy) => Policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public static class PolicyHelpers
    {
        public static bool IsTransient(Exception ex)
        {
            if (ex == null) return false;

            // Consider IO-related exceptions transient (e.g., file lock, temporary network drives)
            if (ex is IOException) return true;
            if (ex is UnauthorizedAccessException) return true;
            if (ex is PathTooLongException) return true;

            // Keep a conservative fallback for unexpected exceptions
            if (ex is TimeoutException) return true;

            return false;
        }
    }
}