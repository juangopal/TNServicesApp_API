using TNServicesApp_API.Models;

namespace TNServicesApp_API.Repositories.IRepositories
{
    public interface IDashboardRepository
    {
        Task<DataAccessResponse<object>> GetSslcDataAsync();
        Task<DataAccessResponse<object>> GetHscDataAsync();
        Task<DataAccessResponse<object>> SSLCInsertDataAsync(StudentsInsertRequest sslcData);
        Task<DataAccessResponse<object>> HSCInsertDataAsync(HSC_InsertRequest hscData);
    }
}