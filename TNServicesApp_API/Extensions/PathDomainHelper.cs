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

        /// <summary>
        /// Maps a LOGICAL domain key (the value embedded in the JWT `domain`
        /// claim and used by the FE's DomainRoute) to the corresponding DB
        /// name. Used by domain-agnostic endpoints (/api/auth/refresh,
        /// /api/auth/logout) where there is no {domain} segment in the path.
        ///
        ///   "education" → "GradeManagementSystem"
        ///   "social"    → "SocialDB"
        ///   "sports"    → "SportsDB"
        ///
        /// Keep this in sync with ResolveFromPath above.
        /// </summary>
        public static string? ResolveFromDomainKey(string? domainKey)
        {
            if (string.IsNullOrWhiteSpace(domainKey)) return null;

            return domainKey.Trim().ToLowerInvariant() switch
            {
                "education" => "GradeManagementSystem",
                "social" => "SocialDB",
                "sports" => "SportsDB",
                _ => null
            };
        }
    }
}
