using JiwaFinancials.Jiwa.JiwaServiceModel;
using Microsoft.Extensions.Caching.Memory;

namespace JiwaCustomerPortal.Services;

// Serves a product's primary picture as an ordinary image URL (/products/image/{inventoryId}), so catalogue tiles can use
// <img loading="lazy"> and the browser caches them, instead of pushing base64 data through the live connection.
// The picture is read from the Jiwa API with the signed-in user's own session, and kept in memory for a while.
public static class ProductImageEndpoint
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    public static IEndpointRouteBuilder MapProductImageEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/products/image/{inventoryId}", async (HttpContext context, string inventoryId, IMemoryCache cache, ILoggerFactory loggerFactory) =>
        {
            WebPortalUserSession? session = PortalAuthentication.GetSession(context.User);
            if (session == null || string.IsNullOrWhiteSpace(session.Id))
            {
                return Results.Unauthorized();
            }

            if (string.IsNullOrWhiteSpace(inventoryId) || inventoryId.Length > 50)
            {
                return Results.NotFound();
            }

            byte[] picture;
            try
            {
                picture = await GetPictureAsync(cache, inventoryId, session.Id, context.RequestAborted);
            }
            catch (ServiceStack.WebServiceException ex) when (ex.StatusCode == 401 || ex.StatusCode == 403)
            {
                return Results.StatusCode(ex.StatusCode);
            }
            catch (OperationCanceledException)
            {
                return Results.NoContent();
            }
            catch (Exception ex)
            {
                loggerFactory.CreateLogger("ProductImages").LogWarning(ex, "Could not read the picture for inventory item {InventoryID}", inventoryId);
                return Results.StatusCode(502);
            }

            if (picture.Length == 0)
            {
                return Results.NotFound();
            }

            context.Response.Headers.CacheControl = "private, max-age=1800";
            return Results.File(picture, ContentTypeOf(picture));
        }).RequireAuthorization();

        return endpoints;
    }

    // The picture for an item, through the shared cache; empty when the item has none. Throws on other API errors.
    public static async Task<byte[]> GetPictureAsync(IMemoryCache cache, string inventoryId, string sessionId, CancellationToken cancellationToken = default)
    {
        string cacheKey = "product-image:" + inventoryId;
        if (cache.TryGetValue(cacheKey, out byte[]? cached) && cached != null)
        {
            return cached;
        }

        byte[]? picture;
        try
        {
            picture = await JiwaAPI.GetAsync<byte[]>(new InventoryPictureGETRequest { InventoryID = inventoryId }, sessionId, null, cancellationToken);
        }
        catch (ServiceStack.WebServiceException ex) when (ex.StatusCode == 404)
        {
            picture = null;
        }

        // An empty array is cached too, so items without a picture are not asked for again on every page.
        picture ??= Array.Empty<byte>();
        cache.Set(cacheKey, picture, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheDuration, Size = Math.Max(1, picture.Length) });
        return picture;
    }

    // Jiwa stores pictures without a file name, so the type is read from the first bytes.
    private static string ContentTypeOf(byte[] data)
    {
        if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8) return "image/jpeg";
        if (data.Length > 3 && data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F') return "image/gif";
        if (data.Length > 11 && data[0] == (byte)'R' && data[1] == (byte)'I' && data[8] == (byte)'W' && data[9] == (byte)'E') return "image/webp";
        if (data.Length > 1 && data[0] == (byte)'B' && data[1] == (byte)'M') return "image/bmp";
        return "image/png";
    }
}
