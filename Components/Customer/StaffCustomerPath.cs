namespace JiwaCustomerPortal.Components.Customer;

// Addresses of the staff customer pages: /Customers/{AccountNo} (summary) and /Customers/{AccountNo}/Orders, /Quotes,
// /Billing and /Account (contacts and addresses).
public static class StaffCustomerPath
{
    public static string For(string? accountNo, string? page = null)
    {
        string path = "/Customers/" + Uri.EscapeDataString(accountNo?.Trim() ?? string.Empty);
        return string.IsNullOrEmpty(page) ? path : $"{path}/{page}";
    }

    // The page name at the end of a staff customer address, eg "Quotes" from /Customers/1001/Quotes?x=y; empty for the summary.
    public static string PageOf(string uri)
    {
        string[] segments = new Uri(uri).AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 3 && segments[0].Equals("Customers", StringComparison.OrdinalIgnoreCase) ? segments[2] : string.Empty;
    }
}
