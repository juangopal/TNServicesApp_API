namespace TNServicesApp_API.Extensions
{
    /// <summary>
    /// Extracts the LOGICAL domain (education / sports / medicine) from a request
    /// path such as "/api/education/auth/login". This is NOT the DB domain —
    /// use PathDomainHelper.ResolveFromPath for DB connection selection.
    /// </summary>
    public static class LogicalDomain
    {
        public static string FromPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;

            // "/api/education/auth/login" → ["", "api", "education", "auth", "login"]
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 &&
                   parts[0].Equals("api", StringComparison.OrdinalIgnoreCase)
                ? parts[1].ToLowerInvariant()
                : string.Empty;
        }
    }
}
