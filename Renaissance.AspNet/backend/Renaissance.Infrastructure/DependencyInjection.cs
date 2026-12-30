using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.Services;
using Renaissance.Infrastructure.Backup;
using Renaissance.Infrastructure.Persistence;
using Renaissance.Infrastructure.Services;

namespace Renaissance.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<RenaissanceDbContext>(options =>
        {
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection"));
            options.ConfigureWarnings(w =>
                w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });
        services.Configure<Security.JwtOptions>(configuration.GetSection(Security.JwtOptions.SectionName));
        services.Configure<BackupOptions>(configuration.GetSection(BackupOptions.SectionName));
        services.Configure<DeploymentOptions>(configuration.GetSection(DeploymentOptions.SectionName));
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<RenaissanceDbContext>());
        services.AddScoped<IBackupService, Services.DatabaseBackupService>();
        services.AddScoped<IRecordsExportService, Services.RecordsExportService>();
        services.AddSingleton<IDrugListFile, Services.DrugListFile>();
        services.AddScoped<IFieldForwardService, Services.FieldForwardService>();
        services.AddScoped<ICloudConnectionService, Services.CloudConnectionService>();
        services.AddScoped<IOutreachComputerService, Services.OutreachComputerService>();
        services.AddSingleton<Services.CloudClient>();
        services.AddSingleton<ILanServerLauncher, Services.LanServerLauncher>();
        services.AddScoped<IClientNumberGenerator, ClientNumberGenerator>();
        services.AddHttpClient("CloudMedReach");
        services.AddSingleton<IPasswordHasher, Security.Pbkdf2PasswordHasher>();
        services.Configure<Services.EmailOptions>(configuration.GetSection(Services.EmailOptions.SectionName));
        services.AddSingleton<IEmailSender, Services.SmtpEmailSender>();
        services.AddSingleton<IPasswordResetCodes, Security.PasswordResetCodes>();
        services.AddSingleton<IJwtTokenGenerator, Security.JwtTokenGenerator>();
        return services;
    }
}
