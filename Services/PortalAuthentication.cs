using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using JiwaFinancials.Jiwa.JiwaServiceModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace JiwaCustomerPortal.Services;

// The signed-in portal user is held in an encrypted, HttpOnly authentication cookie rather than in browser local storage.
// That lets pages render on the server without a live connection (static server rendering and prerendering), and keeps the
// Jiwa API session ID out of reach of page scripts.
//
// Sign-in itself still happens in the interactive SignIn component (it needs the multiple-identity picker and the staff
// switch), but a cookie can only be written during an ordinary HTTP request. So when the Jiwa API accepts the credentials,
// the component protects the session in a short-lived, single-use ticket and the browser POSTs it to /account/signin-complete,
// which writes the cookie and redirects - the same pattern the integration sign-in already uses for its result.
public static class PortalAuthentication
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string SessionClaimType = "jiwa_portal_session";
    private const string ValidatedAtItem = "jiwa_validated_at";
    private static readonly TimeSpan RevalidationInterval = TimeSpan.FromMinutes(2);

    public static IServiceCollection AddPortalAuthentication(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddSingleton<PortalSignInTicketProtector>();
        services.AddAuthentication(Scheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "JiwaCustomerPortal.Auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.LoginPath = "/User/SignIn";
                options.LogoutPath = "/account/signout";
                options.AccessDeniedPath = "/User/SignIn";
                options.ExpireTimeSpan = TimeSpan.FromDays(14);
                options.SlidingExpiration = true;
                options.Events.OnValidatePrincipal = ValidatePrincipalAsync;
            });
        services.AddAuthorization();
        services.AddCascadingAuthenticationState();
        return services;
    }

    public static ClaimsPrincipal CreatePrincipal(WebPortalUserSession session)
    {
        bool isStaff = session.AuthProvider == "credentials";
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, (isStaff ? session.JiwaStaffID : session.DebtorContactNameID) ?? string.Empty),
            new Claim(ClaimTypes.Name, (isStaff ? session.JiwaStaffUsername : session.DebtorContactNameEmailAddress) ?? string.Empty),
            new Claim(ClaimTypes.Role, isStaff ? "Staff" : session.IsAdminRole ? "CustomerAdmin" : "Customer"),
            new Claim(SessionClaimType, JsonSerializer.Serialize(session)),
        ];

        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
    }

    public static WebPortalUserSession? GetSession(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        string? json = principal.FindFirst(SessionClaimType)?.Value;
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<WebPortalUserSession>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Only keep the fields relevant to how the user signed in, so staff details are never stored for a customer and vice versa.
    public static WebPortalUserSession Normalise(WebPortalUserSession session)
    {
        if (session.AuthProvider == "credentials")
        {
            session.DebtorContactNameID = null;
            session.DebtorContactNameTitle = null;
            session.DebtorContactNameFirstName = null;
            session.DebtorContactNameSurname = null;
            session.DebtorContactNameEmailAddress = null;
            session.DebtorID = null;
            session.DebtorName = null;
        }
        else
        {
            session.JiwaStaffID = null;
            session.JiwaStaffUsername = null;
            session.JiwaStaffTitle = null;
            session.JiwaStaffFirstname = null;
            session.JiwaStaffSurname = null;
            session.JiwaStaffEmailAddress = null;
        }

        return session;
    }

    public static IEndpointRouteBuilder MapPortalAuthenticationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Single-use ticket from the SignIn component. No antiforgery token: the protected ticket can only have been produced by this
        // server for credentials that were just verified, it expires in two minutes, and it can be redeemed once.
        endpoints.MapPost("/account/signin-complete", async (HttpContext context, [FromForm] string? token, PortalSignInTicketProtector protector, StaffLoginWhitelist whitelist, ILoggerFactory loggerFactory) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (string.IsNullOrEmpty(token) || !protector.TryRedeem(token, out PortalSignInTicket? ticket))
            {
                return Results.Redirect("/User/SignIn?expired=1");
            }

            if (ticket.Session.AuthProvider == "credentials" && !whitelist.IsAllowed(context.Connection.RemoteIpAddress))
            {
                loggerFactory.CreateLogger("PortalAuthentication").LogWarning("Staff sign-in completion denied for remote IP {RemoteIpAddress}.", context.Connection.RemoteIpAddress);
                return Results.Redirect("/User/SignIn");
            }

            AuthenticationProperties properties = new() { IsPersistent = ticket.RememberMe };
            properties.Items[ValidatedAtItem] = DateTimeOffset.UtcNow.ToString("O");
            await context.SignInAsync(Scheme, CreatePrincipal(Normalise(ticket.Session)), properties);

            return Results.LocalRedirect(SafeReturnUrl(ticket.ReturnUrl));
        }).DisableAntiforgery();

        endpoints.MapPost("/account/signout", async (HttpContext context, [FromForm] string? returnUrl) =>
        {
            WebPortalUserSession? session = GetSession(context.User);
            if (session?.Id != null)
            {
                try
                {
                    await JiwaAPI.GetAsync(new LogoutGetRequest(), jiwaAPISessionId: session.Id);
                }
                catch (Exception)
                {
                    // The Jiwa session may already have expired; signing out of the portal still proceeds.
                }
            }

            await context.SignOutAsync(Scheme);
            return Results.LocalRedirect(SafeReturnUrl(returnUrl ?? "/User/SignOut"));
        });

        return endpoints;
    }

    // Only allow redirects within this site.
    public static string SafeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl))
        {
            return "/";
        }

        if (Uri.TryCreate(returnUrl, UriKind.Absolute, out Uri? absolute))
        {
            returnUrl = absolute.PathAndQuery;
        }

        return returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\") ? returnUrl : "/";
    }

    // Re-check the Jiwa session every couple of minutes, so an expired or revoked Jiwa session, a removed portal role, or a staff
    // user outside the allowed networks stops being treated as signed in.
    private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        WebPortalUserSession? session = GetSession(context.Principal);
        if (session?.Id == null)
        {
            await RejectAsync(context);
            return;
        }

        if (session.AuthProvider == "credentials")
        {
            StaffLoginWhitelist whitelist = context.HttpContext.RequestServices.GetRequiredService<StaffLoginWhitelist>();
            if (!whitelist.IsAllowed(context.HttpContext.Connection.RemoteIpAddress))
            {
                await RejectAsync(context);
                return;
            }
        }

        if (context.Properties.Items.TryGetValue(ValidatedAtItem, out string? validatedAt)
            && DateTimeOffset.TryParse(validatedAt, out DateTimeOffset validated)
            && DateTimeOffset.UtcNow - validated < RevalidationInterval)
        {
            return;
        }

        try
        {
            await JiwaAPI.GetAsync(new AuthCurrentSessionGETRequest(), jiwaAPISessionId: session.Id);

            if (session.AuthProvider != "credentials")
            {
                DebtorContactNameCustomerWebPortalRoleGETResponse roles = await JiwaAPI.GetAsync(new DebtorContactNameCustomerWebPortalRoleGETRequest(), jiwaAPISessionId: session.Id);
                if (roles.Roles == null || (!roles.Roles.Contains("User") && !roles.Roles.Contains("Admin")))
                {
                    await RejectAsync(context);
                    return;
                }

                bool isAdmin = roles.Roles.Contains("Admin");
                if (isAdmin != session.IsAdminRole)
                {
                    session.IsAdminRole = isAdmin;
                    context.ReplacePrincipal(CreatePrincipal(session));
                }
            }
        }
        catch (ServiceStack.WebServiceException ex) when (ex.StatusCode is 401 or 403)
        {
            await RejectAsync(context);
            return;
        }
        catch (Exception)
        {
            // The Jiwa API is unreachable or failed: keep the user signed in and try again on a later request.
            return;
        }

        context.Properties.Items[ValidatedAtItem] = DateTimeOffset.UtcNow.ToString("O");
        context.ShouldRenew = true;
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(Scheme);
    }
}

public sealed record PortalSignInTicket(string Id, WebPortalUserSession Session, bool RememberMe, string? ReturnUrl);

public sealed class PortalSignInTicketProtector
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private readonly ITimeLimitedDataProtector protector;
    private readonly IMemoryCache redeemed;

    public PortalSignInTicketProtector(IDataProtectionProvider provider, IMemoryCache memoryCache)
    {
        protector = provider.CreateProtector("JiwaCustomerPortal.PortalSignInTicket.v1").ToTimeLimitedDataProtector();
        redeemed = memoryCache;
    }

    public string Protect(WebPortalUserSession session, bool rememberMe, string? returnUrl)
    {
        PortalSignInTicket ticket = new(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), session, rememberMe, returnUrl);
        return protector.Protect(JsonSerializer.Serialize(ticket), Lifetime);
    }

    public bool TryRedeem(string token, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out PortalSignInTicket? ticket)
    {
        ticket = null;
        try
        {
            ticket = JsonSerializer.Deserialize<PortalSignInTicket>(protector.Unprotect(token));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            return false;
        }

        if (ticket == null)
        {
            return false;
        }

        string key = "portal-signin-ticket:" + ticket.Id;
        lock (redeemed)
        {
            if (redeemed.TryGetValue(key, out _))
            {
                ticket = null;
                return false;
            }

            redeemed.Set(key, true, Lifetime);
        }

        return true;
    }
}
