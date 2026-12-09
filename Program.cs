using JiwaCustomerPortal.Components;
using ServiceStack;
using Microsoft.FluentUI.AspNetCore.Components;
using JiwaCustomerPortal.Services;
using Microsoft.AspNetCore.Components;
using System.Net;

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
            try
            {
                Task readConfigTask = Task.Run(async () =>
                {
                    await Config.ReadSettingsFromAPI();
                });
                readConfigTask.Wait();
            }
            catch (Exception ex)
            {
                // wrap the exception with something more obvious to the operator what the problem is.
                throw new Exception($"Could not read the Config settings from the API - ensure the Jiwa API is running and you have configured in appsettings.json the correct value for JiwaAPIURL and JiwaAPIKey. Also ensure route permissions are set appropriately. {ex.GetInnerMostException().Message}", ex);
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
