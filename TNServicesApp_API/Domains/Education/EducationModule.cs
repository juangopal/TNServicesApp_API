using TNServicesApp_API.Common.Auth;   // [02-01-2027] ISessionThemeSource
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
        // [02-01-2027] change 058: the old dashboard (its routes, repository and tables) is removed: nothing used it
        services.AddSingleton<IEducationUsersRepository, EducationUsersRepository>();   // [18-12-2026] User management
        services.AddSingleton<IEducationRegistryRepository, EducationRegistryRepository>();
        services.AddSingleton<InvitationSender>();   // [01-01-2027] change 055: sending invitations (Confirm, Send again, the background send of updated ones)
        services.AddSingleton<CeremonyDataWorker>();   // [02-01-2027] change 059: deletes a closed ceremony's personal data (rows, then stored files)
        services.AddHostedService(sp => sp.GetRequiredService<CeremonyDataWorker>());
        services.AddSingleton<BackupWorker>();   // [02-01-2027] change 069: data recovery (the full and log backups, Settings > Data recovery)
        services.AddHostedService(sp => sp.GetRequiredService<BackupWorker>());
        services.AddSingleton<NavigationAccess>();   // [01-01-2027] change 054: the menu switches the server checks (NavPage)   // [20-12-2026] constituencies, schools, students (021)
        // [27-12-2026] the current ceremony is the main title of every education mail (MailHeadings asks the domain's source)
        services.AddKeyedSingleton<IMailTitleSource>(DomainCodes.Education, (sp, _) => sp.GetRequiredService<IEducationRegistryRepository>());
        // [02-01-2027] the person's own theme goes with the sign-in and page-load answers (faster first paint in it)
        services.AddKeyedSingleton<ISessionThemeSource>(DomainCodes.Education, (sp, _) => (EducationUsersRepository)sp.GetRequiredService<IEducationUsersRepository>());
    }
}
