using GodValley.Application.Abstractions;
using GodValley.Application.Features.Customers;
using GodValley.Infrastructure.Identity;
using GodValley.Infrastructure.Persistence;
using GodValley.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GodValley.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
                               ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");

        services.AddDbContext<AppDbContext>((sp, options) => options.UseNpgsql(connectionString, npgsql =>
        {
            npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
            npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
        }).AddInterceptors(new ActivityLogInterceptor(sp.GetService<ICurrentUser>()), new LiveUpdateInterceptor(sp.GetRequiredService<ILiveUpdates>())));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddSingleton<IClock, NepalClock>();
        services.AddSingleton<ILiveUpdates, LiveUpdates>();
        services.AddSingleton<IRoleAccess, RoleAccess>();
        services.AddSingleton<IStaffBranches, StaffBranches>();
        services.AddScoped<ICodeGenerator, CodeGenerator>();
        services.Configure<SmtpOptions>(configuration.GetSection("Smtp"));
        services.AddScoped<IEmailService, SmtpEmailService>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<IChatFileStore, ChatFileStore>();
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<ICustomerDirectory, CustomerDirectory>();
        services.AddScoped<DbSeeder>();
        return services;
    }

    /// <summary>Registers ASP.NET Core Identity stores. The web host adds cookies and sign-in on top.</summary>
    public static IdentityBuilder AddIdentityStores(this IServiceCollection services) =>
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.SignIn.RequireConfirmedAccount = false;
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>();
}
