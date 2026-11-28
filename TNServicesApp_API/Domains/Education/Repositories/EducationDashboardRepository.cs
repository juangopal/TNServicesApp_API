using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Models;

namespace TNServicesApp_API.Domains.Education.Repositories;

public interface IEducationDashboardRepository
{
    Task<SqlRawResult> GetSslcSummaryAsync(CancellationToken ct);
    Task<SqlRawResult> GetHscSummaryAsync(CancellationToken ct);
    Task<SqlResult<InsertedDto>> InsertSslcAsync(StudentsInsertRequest request, CancellationToken ct);
    Task<SqlResult<InsertedDto>> InsertHscAsync(HscInsertRequest request, CancellationToken ct);
}

public sealed class InsertedDto
{
    public int RegisterId { get; set; }
}

/// <summary>Education database access. Stateless → singleton.</summary>
public sealed class EducationDashboardRepository(IDataAccess db) : IEducationDashboardRepository
{
    public Task<SqlRawResult> GetSslcSummaryAsync(CancellationToken ct) =>
        db.ExecuteRawAsync(DomainCodes.Education, "dbo.TNS_001_SP_SSLCSummary", "SSLC_Summary", null, ct);

    public Task<SqlRawResult> GetHscSummaryAsync(CancellationToken ct) =>
        db.ExecuteRawAsync(DomainCodes.Education, "dbo.TNS_002_SP_HSCSummary", "HSC_Summary", null, ct);

    public Task<SqlResult<InsertedDto>> InsertSslcAsync(StudentsInsertRequest r, CancellationToken ct) =>
        db.ExecuteAsync<InsertedDto>(DomainCodes.Education, "dbo.TNS_003_SP_SSLC_Register", "insert", r, ct);

    public Task<SqlResult<InsertedDto>> InsertHscAsync(HscInsertRequest r, CancellationToken ct) =>
        db.ExecuteAsync<InsertedDto>(DomainCodes.Education, "dbo.TNS_004_SP_HSLC_Register", "insert", r, ct);
}
