using Microsoft.AspNetCore.Identity;
using TNServicesApp_API.DataAccess;
using TNServicesApp_API.Extensions;
using TNServicesApp_API.Models;
using TNServicesApp_API.Repositories.IRepositories;

namespace TNServicesApp_API.Repositories
{
    public class AuthRepository : IAuthRepository
    {
        private readonly IDataAccess _dataAccess;
        private readonly IConfiguration _configuration;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IPasswordHasher<object> _passwordHasher;
        private readonly ILogger<AuthRepository> _logger;

        public AuthRepository(
            IDataAccess dataAccess,
            IConfiguration configuration,
            IHttpContextAccessor httpContextAccessor,
            IPasswordHasher<object> passwordHasher,
            ILogger<AuthRepository> logger)
        {
            _dataAccess = dataAccess;
            _configuration = configuration;
            _httpContextAccessor = httpContextAccessor;
            _passwordHasher = passwordHasher;
            _logger = logger;
        }

        /// <summary>
        /// Reads the request path → decides the domain (if/else) → returns "sports", "education", etc.
        /// Throws if the path doesn't match a known domain — this is a configuration error,
        /// not a user error, so it should never reach the FE as a 4xx.
        /// </summary>
        private string GetDomainFromPath()
        {
            var path = _httpContextAccessor.HttpContext?.Request.Path.Value;
            var domain = PathDomainHelper.ResolveFromPath(path);

            if (string.IsNullOrWhiteSpace(domain))
            {
                _logger.LogError(
                    "Could not resolve a known domain from path '{Path}'.", path);
                throw new InvalidOperationException(
                    "Auth endpoint was reached without a valid domain in the route.");
            }

            return domain;
        }

        public async Task<DataAccessResponse> SchoolStaffRegisterRepo(StaffRegister inputJson, CancellationToken cancellationToken = default)
        {
            // 🔑 Domain decided here from the path — passed as domainOverride
            var domain = GetDomainFromPath();

            var existingParameters = new QueryInputRequest
            {
                QueryJSON = new { inputJson.name },
                QueryType = "user-exist"
            };

            var existing = await _dataAccess.ExecuteStoredProcedureAsync(
                "TNS_006_SP_Staff_Register",
                existingParameters, cancellationToken, domain); // 🔓 bypass JWT resolution

            if (UserExists(existing))
            {
                return existing;
            }

            // 3. Hash the password — random salt embedded automatically
            var hashedPassword = _passwordHasher.HashPassword(null, inputJson.password);

            var payload = new StaffRegister
            {
                phone = inputJson.phone,
                password = hashedPassword,
                roleId = inputJson.roleId,
                name = inputJson.name,
                area = inputJson.area,
                district = inputJson.district,
                pincode = inputJson.pincode,
                email = inputJson.email,
                role = inputJson.role,
                isActive = inputJson.isActive,
                gender = inputJson.gender
            };

            var parameters = new QueryInputRequest
            {
                QueryJSON = payload,
                QueryType = "new-user"
            };

            return await _dataAccess.ExecuteStoredProcedureAsync(
                "TNS_006_SP_Staff_Register",
                parameters, cancellationToken, domain); // 🔓 bypass JWT resolution
        }

        private static bool UserExists(DataAccessResponse response)
        {
            return response.OutJSON is { } outJson &&
                   outJson.ValueKind == System.Text.Json.JsonValueKind.Object &&
                   outJson.TryGetProperty("userExists", out var userExists) &&
                   userExists.ValueKind == System.Text.Json.JsonValueKind.True;
        }
    }
}
