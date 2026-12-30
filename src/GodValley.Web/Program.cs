using GodValley.Application;
using GodValley.Application.Abstractions;
using GodValley.Infrastructure;
using GodValley.Infrastructure.Identity;
using GodValley.Infrastructure.Persistence;
using GodValley.Infrastructure.Services;
using GodValley.Web.Components;
using GodValley.Web.Components.Account;
using GodValley.Web.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(o => o.DetailedErrors = builder.Environment.IsDevelopment());

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
// Uploaded pictures. In production set Storage:UploadsPath to a folder outside the app so redeploys don't wipe it.
var uploadsPath = builder.Configuration["Storage:UploadsPath"] is { Length: > 0 } configuredUploads
    ? Path.GetFullPath(configuredUploads)
    : Path.Combine(builder.Environment.WebRootPath, "uploads");
builder.Services.Configure<FileStorageOptions>(o =>
{
    o.RootPath = uploadsPath;
    o.RequestPath = "/uploads";
});

// Photos and videos in chats are private, so they are kept outside the folders the site serves (see /chat-files below).
var chatFilesPath = builder.Configuration["Storage:ChatFilesPath"] is { Length: > 0 } configuredChat ? Path.GetFullPath(configuredChat)
    : builder.Configuration["Storage:UploadsPath"] is { Length: > 0 } ? Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(uploadsPath))!, "chat")
    : Path.Combine(builder.Environment.ContentRootPath, "App_Data", "chat");
foreach (var served in new[] { builder.Environment.WebRootPath, uploadsPath })
    if ((chatFilesPath + Path.DirectorySeparatorChar).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(served)) + Path.DirectorySeparatorChar))
        throw new InvalidOperationException("Storage:ChatFilesPath must be outside wwwroot and the uploads folder, or private files would be public.");
builder.Services.Configure<ChatFileOptions>(o => o.RootPath = chatFilesPath);

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.ExpireTimeSpan = TimeSpan.FromDays(7);
    o.SlidingExpiration = true;
});
builder.Services.AddPermissionPolicies();
// A changed role or a locked login takes effect within this time; what a role may do changes immediately.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));
builder.Services.AddIdentityStores()
    .AddSignInManager()
    .AddDefaultTokenProviders()
    .AddClaimsPrincipalFactory<AppClaimsFactory>();
builder.Services.AddScoped<IEmailSender<ApplicationUser>, IdentityEmailSender>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<ServiceRunner>();
builder.Services.AddScoped<PageNotice>();
builder.Services.AddHostedService<EveryMinuteWorker>();
builder.Services.AddScoped<RecentBookings>();
builder.Services.AddSingleton<IBookingLinks, BookingLinks>();
// Keys sign login cookies and booking links. Keep them in a stable folder in production so links survive restarts.
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
    builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keysPath)).SetApplicationName("GodValleyResort");
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

var app = builder.Build();

// Create or upgrade the database and load the starting data.
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
}

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

Directory.CreateDirectory(uploadsPath);
app.UseStaticFiles();
if (!uploadsPath.StartsWith(Path.GetFullPath(app.Environment.WebRootPath)))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(uploadsPath),
        RequestPath = "/uploads"
    });
}
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapAdditionalIdentityEndpoints();
app.MapChatFiles();

app.Run();

public partial class Program;
