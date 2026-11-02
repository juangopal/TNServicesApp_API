using TNServicesApp_API.Models;

namespace TNServicesApp_API.Repositories.IRepositories
{
    public interface IAuthRepository
    {
        Task<DataAccessResponse> SchoolStaffRegisterRepo(StaffRegister inputJson, CancellationToken cancellationToken = default);
        //Task<DataAccessResponse> LoginRepo(LoginRequest request, CancellationToken cancellationToken = default);
    }
}
