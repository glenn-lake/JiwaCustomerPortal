using System.Text.RegularExpressions;

namespace JiwaCustomerPortal.Options
{
    /// <summary>
    /// Branding settings, bound from the "Branding" section of appsettings.json.
    /// Lets a business brand the portal (name, logo, colour, welcome text, support contact) without code changes.
    /// </summary>
    public partial class BrandingOptions
    {
        /// <summary>Shown in the header and appended to every page title.</summary>
        public string CompanyName { get; set; } = "Customer Portal";

        /// <summary>Header logo. A path relative to wwwroot (e.g. "images/logo.png") or an absolute URL.</summary>
        public string LogoUrl { get; set; } = "favicon.png";

        /// <summary>Optional brand colour as a hex value (#RGB or #RRGGBB). When set, the Fluent brand palette is generated from it.</summary>
        public string? BrandColour { get; set; }

        /// <summary>Subtitle on the home page when nobody is signed in.</summary>
        public string WelcomeText { get; set; } = "View your account, orders, quotes and statements, and order products online.";

        /// <summary>Optional support email address, shown as a "Need help?" line when set.</summary>
        public string? SupportEmail { get; set; }

        /// <summary>Optional support phone number, shown as a "Need help?" line when set.</summary>
        public string? SupportPhone { get; set; }

        /// <summary>CompanyName, or "Customer Portal" when it is blank.</summary>
        public string DisplayName => string.IsNullOrWhiteSpace(CompanyName) ? "Customer Portal" : CompanyName.Trim();

        /// <summary>LogoUrl, or favicon.png when it is blank.</summary>
        public string DisplayLogoUrl => string.IsNullOrWhiteSpace(LogoUrl) ? "favicon.png" : LogoUrl.Trim();

        /// <summary>
        /// BrandColour when it is a valid #RGB or #RRGGBB hex value, otherwise null. The Fluent theme script only accepts
        /// these two forms; an invalid value on the body would make it fall back to the default palette anyway.
        /// </summary>
        public string? ValidBrandColour
        {
            get
            {
                var colour = BrandColour?.Trim();
                return !string.IsNullOrEmpty(colour) && HexColour().IsMatch(colour) ? colour : null;
            }
        }

        /// <summary>True when a support email or phone number is configured.</summary>
        public bool HasSupportContact => !string.IsNullOrWhiteSpace(SupportEmail) || !string.IsNullOrWhiteSpace(SupportPhone);

        [GeneratedRegex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
        private static partial Regex HexColour();
    }
}
