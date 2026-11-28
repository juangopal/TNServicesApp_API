using TNServicesApp_API.Common.Modules;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education.Repositories;

namespace TNServicesApp_API.Domains.Education;

/// <summary>
/// Education domain registration. Everything education-specific is registered
/// here; shared things (auth, mail, files, realtime) come from Common.
/// </summary>
public sealed class EducationModule : IDomainModule
{
    public string Code => DomainCodes.Education;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IEducationDashboardRepository, EducationDashboardRepository>();
    }
}
