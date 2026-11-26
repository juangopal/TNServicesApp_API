using TNServicesApp_API.Models;

namespace TNServicesApp_API.Repositories.IRepositories
{
    public interface IAuthRepository
    {
        Task<DataAccessResponse<object>> LoginAuthenticationRepo(LoginRequest request, CancellationToken cancellationToken = default);
        Task<DataAccessResponse<object>> SchoolStaffRegisterRepo(StaffRegister inputJson, CancellationToken cancellationToken = default);
        Task<DataAccessResponse<object>> RefreshSessionRepo();
        Task<DataAccessResponse<object>> LogoutRepo();
        Task<bool> IsSessionActiveRepo(Guid sessionId);
    }
}