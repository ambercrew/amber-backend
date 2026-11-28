namespace Amber.WebApi;

public static class Constants
{
    public const string RouteTemplate = "api/v{version:apiVersion}/[controller]";

    public static class Roles
    {
        /// <summary>
        /// This role indicates that the user has verified their email.
        /// </summary>
        public const string VerifiedUser = "VerifiedUser";
    }

    public static class Policies
    {
        /// <summary>
        /// The name of the policy used for rate limiting for the auth controller.
        /// </summary>
        public const string AuthRateLimitingPolicyName = "AuthRateLimitingPolicyName";
    }

    public static class Sync
    {
        /// <summary>
        /// Largest push request accepted. Must stay above the app's own push batch cap
        /// (30 MiB), which a single oversized cell may still exceed.
        /// </summary>
        public const long MaxPushRequestBytes = 64 * 1024 * 1024;
    }

    public static class Limits
    {
        /// <summary>
        /// Body size limit for every endpoint but push, which sets its own.
        /// </summary>
        public const long MaxRequestBodyBytes = 1024 * 1024;

        /// <summary>
        /// A body arriving slower than this (after the grace period) is aborted, so slow clients
        /// can't hold a connection and a half-read push open indefinitely.
        /// </summary>
        public const double MinRequestBodyBytesPerSecond = 10 * 1024;

        public static readonly TimeSpan MinRequestBodyDataRateGracePeriod = TimeSpan.FromSeconds(
            10
        );
    }
}
