using TNServicesApp_API.Common.Mail;   // [27-12-2026] the mails' main title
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
        services.AddSingleton<IEducationUsersRepository, EducationUsersRepository>();   // [18-12-2026] User management
        services.AddSingleton<IEducationRegistryRepository, EducationRegistryRepository>();   // [20-12-2026] constituencies, schools, students (021)
        // [27-12-2026] the current ceremony is the main title of every education mail (MailHeadings asks the domain's source)
        services.AddKeyedSingleton<IMailTitleSource>(DomainCodes.Education, (sp, _) => sp.GetRequiredService<IEducationRegistryRepository>());
    }
}
