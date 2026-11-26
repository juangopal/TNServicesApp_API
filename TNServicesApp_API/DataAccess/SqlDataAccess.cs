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

        public SqlDataAccess(IConfiguration configuration, IHttpContextAccessor httpContextAccessor, ILogger<SqlDataAccess> logger)
        {
            _configuration = configuration;
            _logger = logger;
            _httpContextAccessor = httpContextAccessor;
        }

        private string ResolveDomain(string domainOverride)
        {
            if (!string.IsNullOrWhiteSpace(domainOverride)) return domainOverride.Trim();
            var claimDomain = _httpContextAccessor.HttpContext?.User?.FindFirst("domain")?.Value;
            if (string.IsNullOrWhiteSpace(claimDomain)) throw new UnauthorizedAccessException("Missing 'domain' claim.");
            return claimDomain.Trim();
        }

        public async Task<DataAccessResponse<T>> ExecuteStoredProcedureAsync<T>(
            string storedProcedureName,
            QueryInputRequest parameters,
            CancellationToken cancellationToken = default,
            string? domainOverride = null)
        {
            var domain = ResolveDomain(domainOverride);
            var connectionString = _configuration.GetConnectionString(domain) ?? throw new InvalidOperationException($"No connection string for '{domain}'.");

            try
            {
                await using var connection = new SqlConnection(connectionString);
                await using var command = new SqlCommand(storedProcedureName, connection) { CommandType = CommandType.StoredProcedure, CommandTimeout = 30 };

                var queryJson = parameters.QueryJSON == null ? null : JsonSerializer.Serialize(parameters.QueryJSON);
                command.Parameters.Add(new SqlParameter("@QueryJSON", SqlDbType.NVarChar, -1) { Value = queryJson ?? (object)DBNull.Value });
                command.Parameters.Add(new SqlParameter("@QueryType", SqlDbType.NVarChar, 100) { Value = parameters.QueryType ?? (object)DBNull.Value });

                var outJsonParameter = new SqlParameter("@OutJSON", SqlDbType.NVarChar, -1) { Direction = ParameterDirection.Output };
                command.Parameters.Add(outJsonParameter);
                var outStatusParameter = new SqlParameter("@OutStatus", SqlDbType.NVarChar, 20) { Direction = ParameterDirection.Output };
                command.Parameters.Add(outStatusParameter);

                await connection.OpenAsync(cancellationToken);
                await command.ExecuteNonQueryAsync(cancellationToken);

                var outJsonStr = outJsonParameter.Value == DBNull.Value ? null : outJsonParameter.Value?.ToString();
                var outStatus = outStatusParameter.Value == DBNull.Value ? null : outStatusParameter.Value?.ToString();

                var response = new DataAccessResponse<T> { OutStatus = outStatus };

                // 🪄 Automatic SQL to C# conversion
                if (!string.IsNullOrWhiteSpace(outJsonStr))
                {
                    response.OutJSON = JsonSerializer.Deserialize<T>(outJsonStr, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                }

                return response;
            }
            catch (SqlException ex)
            {
                _logger.LogError(ex, "[{Domain}] SQL error in {StoredProcedure}", domain, storedProcedureName);
                throw;
            }
        }
    }
}