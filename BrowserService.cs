using System.Globalization;

namespace JiwaCustomerPortal
{
    // Formats dates the way the user expects. The format comes from the browser's preferred language (the Accept-Language
    // header), so it is known on the server for statically rendered pages as well as interactive ones, without a JavaScript call.
    public class BrowserService
    {
        public BrowserService(IHttpContextAccessor httpContextAccessor)
        {
            string? acceptLanguage = httpContextAccessor.HttpContext?.Request.Headers.AcceptLanguage.ToString();
            string? language = acceptLanguage?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()?.Split(';')[0];

            if (!string.IsNullOrEmpty(language))
            {
                try
                {
                    CultureInfo culture = CultureInfo.GetCultureInfo(language);
                    // Day/month order from the user's culture, always with a four-digit year so dates are never ambiguous.
                    DateFormat = culture.DateTimeFormat.ShortDatePattern.StartsWith("M", StringComparison.OrdinalIgnoreCase) ? "MM/dd/yyyy"
                        : culture.DateTimeFormat.ShortDatePattern.StartsWith("y", StringComparison.OrdinalIgnoreCase) ? "yyyy-MM-dd"
                        : "dd/MM/yyyy";
                }
                catch (CultureNotFoundException)
                {
                    // Keep the default.
                }
            }
        }

        public string DateFormat { get; } = "dd/MM/yyyy";
    }
}
