using Microsoft.Data.SqlClient;
using System.Data;
using System.Text.Json;
using TNServicesApp_API.Models;

namespace TNServicesApp_API.DataAccess
{
    public class SqlDataAccess : IDataAccess
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<SqlDataAccess> _logger;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public SqlDataAccess(
            IConfiguration configuration,
            IHttpContextAccessor httpContextAccessor,
            ILogger<SqlDataAccess> logger)
        {
            _configuration = configuration;
            _logger = logger;
            _httpContextAccessor = httpContextAccessor;
        }

        ///   1. If domainOverride is provided (login/register flow), use it directly — skip JWT.
        ///   2. Otherwise read the signed JWT "domain" claim (authenticated flow).
        private string ResolveDomain(string domainOverride)
        {
            // 🔑 Bypass — repository decided the domain from the route path
            if (!string.IsNullOrWhiteSpace(domainOverride) && domainOverride != null)
                return domainOverride.Trim();

            // 🔒 Normal authenticated flow — domain comes from JWT
            var user = _httpContextAccessor.HttpContext?.User;
            var claimDomain = user?.FindFirst("domain")?.Value;

            if (string.IsNullOrWhiteSpace(claimDomain))
                throw new UnauthorizedAccessException(
                    "Request is missing the 'domain' claim.");

            return claimDomain.Trim();
        }

        private string GetConnectionString(string domain)
        {
            var connStr = _configuration.GetConnectionString(domain);

            if (string.IsNullOrWhiteSpace(connStr))
                throw new InvalidOperationException(
                    $"No connection string configured for domain '{domain}'.");

            return connStr;
        }

        public async Task<DataAccessResponse> ExecuteStoredProcedureAsync(
            string storedProcedureName,
            QueryInputRequest parameters,
            CancellationToken cancellationToken = default,
            string? domainOverride = null)
        {
            var domain = ResolveDomain(domainOverride);
            var connectionString = GetConnectionString(domain);

            try
            {
                await using var connection =
                    new SqlConnection(connectionString);

                await using var command =
                    new SqlCommand(storedProcedureName, connection);

                command.CommandType = CommandType.StoredProcedure;

                // Recommended command timeout
                command.CommandTimeout = 30;

                // QueryJSON
                var queryJson = parameters.QueryJSON == null
                    ? null
                    : JsonSerializer.Serialize(parameters.QueryJSON);

                _logger.LogInformation(
                    "[{Domain}] {SP} QueryJSON: {QueryJSON}",
                    domain, storedProcedureName, queryJson);

                command.Parameters.Add(
                    new SqlParameter("@QueryJSON", SqlDbType.NVarChar, -1)
                    {
                        Value = queryJson ?? (object)DBNull.Value
                    });

                // QueryType
                command.Parameters.Add(
                    new SqlParameter("@QueryType", SqlDbType.NVarChar, 100)
                    {
                        Value = parameters.QueryType ?? (object)DBNull.Value
                    });

                // OutJSON
                var outJsonParameter = new SqlParameter(
                    "@OutJSON",
                    SqlDbType.NVarChar,
                    -1)
                {
                    Direction = ParameterDirection.Output
                };
                command.Parameters.Add(outJsonParameter);

                // OutStatus
                var outStatusParameter = new SqlParameter(
                    "@OutStatus",
                    SqlDbType.NVarChar,
                    20)
                {
                    Direction = ParameterDirection.Output
                };
                command.Parameters.Add(outStatusParameter);

                // 🕐 CancellationToken passed to every async I/O call
                await connection.OpenAsync(cancellationToken);
                await command.ExecuteNonQueryAsync(cancellationToken);

                var outJson = outJsonParameter.Value == DBNull.Value
                        ? null
                        : outJsonParameter.Value?.ToString();

                return new DataAccessResponse
                {
                    OutJSON = string.IsNullOrWhiteSpace(outJson)
                        ? null
                        : JsonSerializer.Deserialize<JsonElement>(outJson),

                    OutStatus = outStatusParameter.Value == DBNull.Value
                        ? null
                        : outStatusParameter.Value?.ToString()
                };
            }
            catch (SqlException ex)
            {
                _logger.LogError(
                    ex,
                    "SQL error while executing stored procedure {StoredProcedure}",
                    storedProcedureName);
                throw;
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning(
                    "Database operation was cancelled for stored procedure {StoredProcedure}",
                    storedProcedureName);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Unexpected error while executing stored procedure {StoredProcedure}",
                    storedProcedureName);
                throw;
            }
        }
    }
}
