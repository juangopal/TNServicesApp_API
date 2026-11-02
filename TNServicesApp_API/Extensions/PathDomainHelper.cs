namespace TNServicesApp_API.Extensions
{
    public class PathDomainHelper
    {
        /// <summary>
        /// Extracts a known domain from a route path such as:
        ///   /api/education/auth/login   → "GradeManagementSystem"
        ///   /api/social/auth/register   → "SocialDB"
        ///   /api/sports/auth/login      → "SportsDB"
        /// Returns null if no known domain is present.
        /// </summary>
        public static string? ResolveFromPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            var p = path.ToLowerInvariant();

            // 🔽 Add new domains here in the future
            if (p.Contains("/api/education/")) return "GradeManagementSystem";
            if (p.Contains("/api/social/")) return "SocialDB";
            if (p.Contains("/api/sports/")) return "SportsDB";

            return null;
        }
    }
}
