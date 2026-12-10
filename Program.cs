using JiwaCustomerPortal.Components;
using ServiceStack;
using Microsoft.FluentUI.AspNetCore.Components;
using JiwaCustomerPortal.Services;
using Microsoft.AspNetCore.Components;
using System.Net;
using Microsoft.AspNetCore.DataProtection;

namespace JiwaCustomerPortal
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Host.UseWindowsService();

            ConfigurationManager configuration = builder.Configuration;
            Config.ShowDiagnostics = configuration.GetValue<bool>("ShowDiagnostics");
            Config.JiwaAPIURL = configuration.GetValue<string>("JiwaAPIURL");
            Config.JiwaAPIKey = configuration.GetValue<string>("JiwaAPIKey");
            Config.AllowCustomerLogin = configuration.GetValue<bool>("AllowCustomerLogin");
            Config.AllowStaffLogin = configuration.GetValue<bool>("AllowStaffLogin");
            Config.CustomFieldsToDisplay = configuration.GetSection("CustomFieldsToDisplay").Get<JiwaCustomerPortal.CustomFieldsToDisplay>();

            // Company name, logo, brand colour, welcome text and support contact (the "Branding" section of appsettings.json)
            builder.Services.Configure<Options.BrandingOptions>(configuration.GetSection("Branding"));

            builder.Services.AddSingleton(new Services.StaffLoginWhitelist(configuration));
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<Services.StaffLoginAccess>();
            builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler>(sp =>
                sp.GetRequiredService<Services.StaffLoginAccess>());

            // HttpClient Factory Registration
            //builder.Services.AddJsonApiClient(Config.JiwaAPIURL); TODO: Find a way for our static JiwaAPI class to use DI to get the JsonApiClient instead of creating it's own instances. The recommended way of using any HttpClient is by using a factory

            // We want to read some config settings and we should wait until thats' finished before proceediing
            // if it fails, it will throw an exception and we'll not be able to start - which is what we want because
            // we can't do anything without the API, and if the call to the API to get some config values fails then we cannot go on.
            // The API may still be starting (or briefly unreachable) when the portal starts, eg after a container restart, so try a few
            // times before giving up: StartupApiAttempts (default 6) tries, StartupApiRetrySeconds (default 10) apart.
            int startupAttempts = Math.Max(1, configuration.GetValue("StartupApiAttempts", 6));
            int startupRetrySeconds = Math.Max(1, configuration.GetValue("StartupApiRetrySeconds", 10));
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Task readConfigTask = Task.Run(async () =>
                    {
                        await Config.ReadSettingsFromAPI();
                    });
                    readConfigTask.Wait();
                    break;
                }
                catch (Exception ex) when (attempt < startupAttempts)
                {
                    Console.Error.WriteLine($"Could not read the Config settings from the Jiwa API at {Config.JiwaAPIURL} (attempt {attempt} of {startupAttempts}): {ex.GetInnerMostException().Message}. Retrying in {startupRetrySeconds}s.");
                    Thread.Sleep(TimeSpan.FromSeconds(startupRetrySeconds));
                }
                catch (Exception ex)
                {
                    // wrap the exception with something more obvious to the operator what the problem is.
                    throw new Exception($"Could not read the Config settings from the API - ensure the Jiwa API is running and you have configured in appsettings.json the correct value for JiwaAPIURL and JiwaAPIKey. Also ensure route permissions are set appropriately. {ex.GetInnerMostException().Message}", ex);
                }
            }

            // Keys that encrypt the sign-in cookie and the sign-in, view-as and integration tickets. By default ASP.NET keeps them
            // in the user profile, which a container loses on every restart (signing everyone out), so in a container set one of:
            //  - DataProtection:KeysBlobUri: a blob URL with a SAS token (read/write) in an Azure Storage account;
            //  - DataProtection:KeysFolder: a folder on persistent storage, eg an Azure Files volume.
            // The fixed application name keeps the same keys valid if the app's install folder changes.
            var dataProtection = builder.Services.AddDataProtection().SetApplicationName("JiwaCustomerPortal");
            string? keysBlobUri = configuration["DataProtection:KeysBlobUri"];
            string? keysFolder = configuration["DataProtection:KeysFolder"];
            if (!string.IsNullOrWhiteSpace(keysBlobUri))
            {
                dataProtection.PersistKeysToAzureBlobStorage(new Uri(keysBlobUri));
            }
            else if (!string.IsNullOrWhiteSpace(keysFolder))
            {
                dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysFolder));
            }

            // Add services to the container.
            builder.Services.AddRazorComponents()
                .AddInteractiveServerComponents();

            // API controllers: integration authentication and integration ticket redemption
            builder.Services.AddControllers();

            // Fluent UI components (layout, navigation, buttons, data grid, dialogs, theme)
            builder.Services.AddFluentUIComponents();

            // Date display format for the current user, from their browser language
            builder.Services.AddScoped<BrowserService>();

            // Signed-in users are held in an encrypted authentication cookie (see Services/PortalAuthentication.cs)
            builder.Services.AddPortalAuthentication();
            builder.Services.AddScoped<WebPortalUserSessionStateContainer>();
            builder.Services.AddSingleton<Services.IntegrationAuthenticationResultProtector>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<Services.IntegrationTickets>();

            var app = builder.Build();

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Error");
            }

            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/integration/auth") ||
                    context.Request.Path.StartsWithSegments("/integration/ticket"))
                {
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.Headers.Pragma = "no-cache";
                    context.Response.Headers["Referrer-Policy"] = "no-referrer";
                }
                await next();
            });

            app.UseStaticFiles();
            app.MapStaticAssets();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseAntiforgery();

            app.MapPortalAuthenticationEndpoints();
            app.MapProductImageEndpoint();

            app.MapRazorComponents<App>()
                .AddInteractiveServerRenderMode();

            app.MapControllers();

            app.Run();
        }
    }
}
