using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.Data;

public interface IDataAccess
{
    /// <summary>Runs a proc in the domain's database that returns { code, message, data } in @OutJSON.</summary>
    Task<SqlResult<T>> ExecuteAsync<T>(string domain, string procedure, string queryType, object? input,
                                       CancellationToken ct = default);

    /// <summary>Runs a proc in the domain's database and returns @OutJSON untouched.</summary>
    Task<SqlRawResult> ExecuteRawAsync(string domain, string procedure, string queryType, object? input,
                                       CancellationToken ct = default);
}

/// <summary>
/// Thin ADO.NET wrapper over the project's stored-procedure contract
/// (@QueryType, @QueryJSON → @OutStatus, @OutJSON). The database is chosen by
/// DOMAIN (each domain has its own DB) — see <see cref="IDomainRegistry"/>.
/// - Parameterised only (no SQL injection surface).
/// - Pooled connections, async I/O, cached JSON options.
/// - SQL error TEXT is never logged or returned (it can contain personal data).
/// </summary>
public sealed class SqlDataAccess(IDomainRegistry domains, ILogger<SqlDataAccess> logger) : IDataAccess
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<SqlResult<T>> ExecuteAsync<T>(string domain, string procedure, string queryType, object? input,
                                                    CancellationToken ct = default)
    {
        var raw = await ExecuteRawAsync(domain, procedure, queryType, input, ct);

        if (string.IsNullOrWhiteSpace(raw.Json))
            return SqlResult<T>.Failed(raw.IsPass ? ErrorCodes.Ok : ErrorCodes.DbError);

        SqlEnvelope<T>? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<SqlEnvelope<T>>(raw.Json, Json);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Unreadable @OutJSON from {Procedure}/{QueryType}", procedure, queryType);
            return SqlResult<T>.Failed(ErrorCodes.DbError);
        }

        return new SqlResult<T>
        {
            Status = raw.Status,
            Code = envelope?.Code ?? (raw.IsPass ? ErrorCodes.Ok : ErrorCodes.DbError),
            Data = envelope is null ? default : envelope.Data
        };
    }

    public async Task<SqlRawResult> ExecuteRawAsync(string domain, string procedure, string queryType, object? input,
                                                    CancellationToken ct = default)
    {
        await using var connection = new SqlConnection(domains.ConnectionString(domain));
        await using var command = new SqlCommand(procedure, connection)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 30
        };

        command.Parameters.Add(new SqlParameter("@QueryType", SqlDbType.VarChar, 50) { Value = queryType });
        command.Parameters.Add(new SqlParameter("@QueryJSON", SqlDbType.NVarChar, -1)
        {
            Value = input is null ? "{}" : JsonSerializer.Serialize(input, Json)
        });
        var outJson = command.Parameters.Add(new SqlParameter("@OutJSON", SqlDbType.NVarChar, -1) { Direction = ParameterDirection.Output });
        var outStatus = command.Parameters.Add(new SqlParameter("@OutStatus", SqlDbType.NVarChar, 20) { Direction = ParameterDirection.Output });

        try
        {
            await connection.OpenAsync(ct);
            await command.ExecuteNonQueryAsync(ct);
        }
        catch (SqlException ex) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException("The caller has gone.", ex, ct);   // [16-12-2026] page closed, not a database error
        }
        // [16-12-2026] InvalidOperationException = no free connection in time (very busy server): also a database problem
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            // Number/line only — message text may contain user data.
            var sql = ex as SqlException;
            logger.LogError("SQL error {Number} at line {Line} in {Domain}/{Procedure}/{QueryType}",
                            sql?.Number, sql?.LineNumber, domain, procedure, queryType);
            throw new DataAccessException(procedure, ex);
        }

        var status = outStatus.Value as string ?? ApiStatus.Fail;
        return new SqlRawResult(status.Trim().ToLowerInvariant(), outJson.Value as string);
    }
}

/// <summary>Wraps database failures so the global handler can answer with a generic DB error.</summary>
public sealed class DataAccessException(string procedure, Exception inner)
    : Exception($"Database call failed: {procedure}", inner);
