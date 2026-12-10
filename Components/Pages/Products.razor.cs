using Microsoft.AspNetCore.Components;
using ServiceStack;
using Item = JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Inventory_Item_ListOR;
using ItemQuery = JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Inventory_Item_List_OR_ImmutableWarehouseQuery;

namespace JiwaCustomerPortal.Components.Pages
{
    // Product catalogue: search, filters with counts, sorting, tiles or a compact list, and a details panel.
    //
    // The portal's product query (/Queries/OR/InventoryItemListImmutableWarehouse) ORs every condition together, apart from
    // the warehouse and web-enabled restrictions the server enforces, so it cannot combine a search with filters. For a
    // catalogue of up to MaxInMemoryItems products the page therefore reads the whole list once (without pictures) and
    // searches, filters, counts and sorts it in memory, which also makes every change instant. A larger catalogue falls back
    // to the server: search and sort still work, page by page, but the filters are not shown.
    public partial class Products
    {
        [Inject] private ILogger<Products> Logger { get; set; } = default!;
        [Inject] private Microsoft.Extensions.Caching.Memory.IMemoryCache MemoryCache { get; set; } = default!;

        private const int MaxInMemoryItems = 5000;
        private const int LoadBatchSize = 1000;
        private const int PageStep = 24;
        private const int FacetPreviewSize = 8;
        private const string ListFields = "InventoryID,PartNo,Description,ClassificationDescription,Category1Description,Category2Description,Category3Description,Category4Description,Category5Description,AvailableStock,InStock,SellPrice,RRPPrice,QuantityDecimalPlaces";

        private static readonly (string Key, string Label)[] SortOptions =
        [
            ("partno", "Part no."),
            ("description", "Description A–Z"),
            ("price", "Price: low to high"),
            ("-price", "Price: high to low"),
            ("-stock", "Most in stock"),
        ];

        private enum Facet { None, Stock, Classification, Category, Price }

        private string? statusMessage;
        private bool Loading = true;
        private bool LoadingMore;

        // In-memory mode: the whole catalogue. Server mode: the rows fetched so far.
        private List<Item> AllItems = new();
        private bool ServerMode;
        private int ServerTotal;
        private CancellationTokenSource? serverSearchCancellation;

        private string? SearchText;
        private string SortKey = "partno";
        private bool ListView;
        private bool FiltersOpen;
        private bool InStockOnly;
        private decimal? MinPrice;
        private decimal? MaxPrice;
        private readonly HashSet<string> SelectedClassifications = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> SelectedCategories = new(StringComparer.OrdinalIgnoreCase);
        private bool ShowAllClassifications;
        private bool ShowAllCategories;
        private int ShowCount = PageStep;

        // Results of the current search, filters and sort (in-memory mode), recomputed when any of them change.
        private List<Item> FilteredItems = new();
        private List<(string Value, int Count)> ClassificationFacet = new();
        private List<(string Value, int Count)> CategoryFacet = new();

        private readonly Dictionary<string, ProductData> ProductDataCache = new();
        private ProductData? SelectedProduct;
        private int SelectedProductImageIndex;

        private string? SessionId => WebPortalUserSessionStateContainer.WebPortalUserSession?.Id;

        // Customers, and staff viewing as a customer, see that customer's catalogue: web-enabled products and their price.
        private string? CustomerDebtorID => WebPortalUserSessionStateContainer.EffectiveDebtorID;
        private bool ShowCustomerPrice => !string.IsNullOrEmpty(CustomerDebtorID);
        private bool WebEnabledOnly => !WebPortalUserSessionStateContainer.IsStaff || ShowCustomerPrice;
        private string PriceLabel => "List price";

        private List<Item> ShownItems => ServerMode ? AllItems : FilteredItems.Take(ShowCount).ToList();
        private int ResultCount => ServerMode ? ServerTotal : FilteredItems.Count;
        private int MoreCount => Math.Max(0, ResultCount - ShownItems.Count);

        private int ActiveFilterCount => (InStockOnly ? 1 : 0) + SelectedClassifications.Count + SelectedCategories.Count + (MinPrice != null || MaxPrice != null ? 1 : 0);

        private string CatalogueSummary => ServerMode ? $"{ServerTotal:N0} matching products" : $"{AllItems.Count:N0} products";

        private string ResultSummary
        {
            get
            {
                if (Loading) return "Loading products…";
                if (ResultCount == 0) return "No matching products";
                string noun = ResultCount == 1 ? "product" : "products";
                return ShownItems.Count < ResultCount ? $"Showing {ShownItems.Count:N0} of {ResultCount:N0} {noun}" : $"{ResultCount:N0} {noun}";
            }
        }

        private string PriceChipText => (MinPrice, MaxPrice) switch
        {
            (decimal min, decimal max) => $"{Price(min)} – {Price(max)}",
            (decimal min, null) => $"From {Price(min)}",
            (null, decimal max) => $"Up to {Price(max)}",
            _ => string.Empty
        };

        protected override async Task OnInitializedAsync()
        {
            try
            {
                await WebPortalUserSessionStateContainer.LoadAsync();
            }
            catch (Exception ex)
            {
                statusMessage = StatusMessage.TextFor(ex, Logger);
                Loading = false;
                return;
            }

            if (WebPortalUserSessionStateContainer.WebPortalUserSession == null)
            {
                NoAuthenticationToken();
                return;
            }

            await LoadCatalogueAsync();
        }

        private ItemQuery NewQuery(int skip, int take) => new()
        {
            Fields = ListFields,
            Skip = skip,
            Take = take,
            Include = "Total",
            Immutable_IN_LogicalID = Config.IN_LogicalID,
            Immutable_WebEnabled = WebEnabledOnly ? true : null
        };

        private async Task LoadCatalogueAsync()
        {
            Loading = true;
            try
            {
                ItemQuery first = NewQuery(0, LoadBatchSize);
                first.OrderBy = "PartNo";
                QueryResponse<Item>? response = await QueryAsync(first);
                if (response == null)
                {
                    return;
                }

                if (response.Total > MaxInMemoryItems)
                {
                    // Too many to hold: search and sort on the server instead.
                    ServerMode = true;
                    await RunServerQueryAsync(reset: true);
                    return;
                }

                List<Item> items = new(response.Results ?? new List<Item>());
                while (items.Count < response.Total)
                {
                    ItemQuery next = NewQuery(items.Count, LoadBatchSize);
                    next.OrderBy = "PartNo";
                    QueryResponse<Item>? page = await QueryAsync(next);
                    if (page?.Results == null || page.Results.Count == 0)
                    {
                        break;
                    }
                    items.AddRange(page.Results);
                }

                AllItems = items;
                Recompute();
            }
            finally
            {
                Loading = false;
            }
        }

        // ---------- In-memory search, filters and facets ----------

        private void Recompute(bool resetPaging = true)
        {
            if (ServerMode)
            {
                return;
            }

            if (resetPaging)
            {
                ShowCount = PageStep;
            }

            string[] terms = (SearchText ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            List<Item> searched = terms.Length == 0 ? AllItems : AllItems.Where(item => terms.All(term => MatchesTerm(item, term))).ToList();

            FilteredItems = Sort(searched.Where(item => Matches(item, Facet.None))).ToList();
            ClassificationFacet = FacetValues(AllItems, searched, item => Matches(item, Facet.Classification), item => item.ClassificationDescription);
            CategoryFacet = FacetValues(AllItems, searched, item => Matches(item, Facet.Category), item => item.Category1Description);
            searchedItems = searched;
        }

        private List<Item> searchedItems = new();

        private static bool MatchesTerm(Item item, string term)
            => Contains(item.PartNo, term) || Contains(item.Description, term) || Contains(item.ClassificationDescription, term)
               || Contains(item.Category1Description, term) || Contains(item.Category2Description, term) || Contains(item.Category3Description, term);

        private static bool Contains(string? value, string term) => value != null && value.Contains(term, StringComparison.OrdinalIgnoreCase);

        // Whether an item passes every active filter except the one being counted, so each facet's counts show what choosing
        // that value would give with the other filters kept.
        private bool Matches(Item item, Facet except)
        {
            if (except != Facet.Stock && InStockOnly && !InStock(item)) return false;
            if (except != Facet.Classification && SelectedClassifications.Count > 0 && !SelectedClassifications.Contains(item.ClassificationDescription?.Trim() ?? string.Empty)) return false;
            if (except != Facet.Category && SelectedCategories.Count > 0 && !SelectedCategories.Contains(item.Category1Description?.Trim() ?? string.Empty)) return false;
            if (except != Facet.Price && MinPrice is decimal min && (item.SellPrice ?? 0) < min) return false;
            if (except != Facet.Price && MaxPrice is decimal max && (item.SellPrice ?? 0) > max) return false;
            return true;
        }

        // Every value of one facet with its count under the current search and other filters. The list keeps the same values in
        // the same order (most products in the whole catalogue first) as filters change, so options don't jump about; values
        // with nothing to show are greyed out rather than removed.
        private static List<(string Value, int Count)> FacetValues(List<Item> allItems, List<Item> searched, Func<Item, bool> matchesOtherFilters, Func<Item, string?> valueOf)
        {
            Dictionary<string, int> totals = new(StringComparer.OrdinalIgnoreCase);
            foreach (Item item in allItems)
            {
                string? value = valueOf(item)?.Trim();
                if (!string.IsNullOrEmpty(value))
                {
                    totals[value] = totals.GetValueOrDefault(value) + 1;
                }
            }

            Dictionary<string, int> counts = totals.Keys.ToDictionary(key => key, _ => 0, StringComparer.OrdinalIgnoreCase);
            foreach (Item item in searched)
            {
                string? value = valueOf(item)?.Trim();
                if (!string.IsNullOrEmpty(value) && matchesOtherFilters(item))
                {
                    counts[value]++;
                }
            }

            return totals.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                         .Select(pair => (pair.Key, counts[pair.Key])).ToList();
        }

        private IEnumerable<(string Value, int Count)> VisibleFacetValues(List<(string Value, int Count)> values, bool showAll)
        {
            if (showAll || values.Count <= FacetPreviewSize)
            {
                return values;
            }
            // Keep selected values visible when the list is collapsed.
            HashSet<string> selected = values == ClassificationFacet ? SelectedClassifications : SelectedCategories;
            return values.Take(FacetPreviewSize).Concat(values.Skip(FacetPreviewSize).Where(v => selected.Contains(v.Value)));
        }

        private int InStockCount => searchedItems.Count(item => InStock(item) && Matches(item, Facet.Stock));

        private IEnumerable<Item> Sort(IEnumerable<Item> items) => SortKey switch
        {
            "description" => items.OrderBy(i => i.Description, StringComparer.OrdinalIgnoreCase),
            "price" => items.OrderBy(i => i.SellPrice ?? 0).ThenBy(i => i.PartNo, StringComparer.OrdinalIgnoreCase),
            "-price" => items.OrderByDescending(i => i.SellPrice ?? 0).ThenBy(i => i.PartNo, StringComparer.OrdinalIgnoreCase),
            "-stock" => items.OrderByDescending(i => i.AvailableStock ?? 0).ThenBy(i => i.PartNo, StringComparer.OrdinalIgnoreCase),
            _ => items.OrderBy(i => i.PartNo, StringComparer.OrdinalIgnoreCase)
        };

        private static string ServerOrderBy(string sortKey) => sortKey switch
        {
            "description" => "Description",
            "price" => "SellPrice,PartNo",
            "-price" => "-SellPrice,PartNo",
            "-stock" => "-AvailableStock,PartNo",
            _ => "PartNo"
        };

        // ---------- Events ----------

        private async Task SearchChangedAsync(string? value)
        {
            SearchText = value;
            if (ServerMode)
            {
                await RunServerQueryAsync(reset: true);
            }
            else
            {
                Recompute();
            }
        }

        private async Task SortChangedAsync(ChangeEventArgs e)
        {
            SortKey = e.Value?.ToString() ?? "partno";
            if (ServerMode)
            {
                await RunServerQueryAsync(reset: true);
            }
            else
            {
                Recompute(resetPaging: false);
            }
        }

        private void Toggle(HashSet<string> set, string value)
        {
            if (!set.Remove(value))
            {
                set.Add(value);
            }
            Recompute();
        }

        private void SetInStockOnly(bool value)
        {
            InStockOnly = value;
            Recompute();
        }

        private void SetPrice(object? value, bool isMin)
        {
            decimal? parsed = decimal.TryParse(value?.ToString(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal number) && number >= 0 ? number : null;
            if (isMin) MinPrice = parsed; else MaxPrice = parsed;
            Recompute();
        }

        private void ClearPrice()
        {
            MinPrice = MaxPrice = null;
            Recompute();
        }

        private void ClearFilters()
        {
            InStockOnly = false;
            MinPrice = MaxPrice = null;
            SelectedClassifications.Clear();
            SelectedCategories.Clear();
            Recompute();
        }

        private async Task ClearAllAsync()
        {
            ClearFilters();
            await SearchChangedAsync(null);
        }

        private async Task ShowMoreAsync()
        {
            if (ServerMode)
            {
                await RunServerQueryAsync(reset: false);
            }
            else
            {
                ShowCount += PageStep;
            }
        }

        // ---------- Server mode (very large catalogues) ----------

        private async Task RunServerQueryAsync(bool reset)
        {
            serverSearchCancellation?.Cancel();
            serverSearchCancellation = new CancellationTokenSource();
            CancellationToken token = serverSearchCancellation.Token;

            ItemQuery query = NewQuery(reset ? 0 : AllItems.Count, PageStep);
            query.OrderBy = ServerOrderBy(SortKey);
            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                // This query ORs its conditions, so these three together find the text in any of them.
                query.PartNoContains = SearchText.Trim();
                query.DescriptionContains = SearchText.Trim();
                query.ClassificationDescriptionContains = SearchText.Trim();
            }

            LoadingMore = !reset;
            try
            {
                QueryResponse<Item>? response = await QueryAsync(query, token);
                if (response == null || token.IsCancellationRequested)
                {
                    return;
                }
                if (reset)
                {
                    AllItems = new List<Item>(response.Results ?? new List<Item>());
                }
                else
                {
                    AllItems.AddRange(response.Results ?? new List<Item>());
                }
                ServerTotal = response.Total;
            }
            finally
            {
                LoadingMore = false;
            }
        }

        // ---------- Details panel ----------

        private async Task SelectAsync(Item item)
        {
            if (item == null)
            {
                return;
            }

            SelectedProductImageIndex = 0;
            if (ProductDataCache.TryGetValue(item.InventoryID, out ProductData? cached))
            {
                SelectedProduct = cached;
                return;
            }

            ProductData productData = new() { Product = item };
            ProductDataCache[item.InventoryID] = productData;
            SelectedProduct = productData;
            StateHasChanged();

            Task<List<ProductGalleryImage>> images = GetImagesAsync(item);
            if (ShowCustomerPrice)
            {
                productData.CustomerSpecificPrice = await LoadCustomerSpecificPriceAsync(item);
                productData.CustomerPriceLoaded = true;
                StateHasChanged();
            }
            productData.GalleryImages = await images;
        }

        private void CloseDetails() => SelectedProduct = null;

        private List<Item> NavigationList => ServerMode ? AllItems : FilteredItems;
        private int SelectedPosition => SelectedProduct == null ? -1 : NavigationList.FindIndex(i => i.InventoryID == SelectedProduct.Product.InventoryID);
        private bool HasPrevious => SelectedPosition > 0;
        private bool HasNext => SelectedPosition >= 0 && SelectedPosition < NavigationList.Count - 1;
        private string SelectedPositionText => SelectedPosition >= 0 ? $"{SelectedPosition + 1:N0} of {ResultCount:N0}" : string.Empty;

        private async Task StepAsync(int direction)
        {
            int position = SelectedPosition + direction;
            if (position < 0 || position >= NavigationList.Count)
            {
                return;
            }
            // Keep the item stepped to visible in the list behind the panel.
            if (!ServerMode && position >= ShowCount)
            {
                ShowCount = position + 1;
            }
            await SelectAsync(NavigationList[position]);
        }

        private async Task<List<ProductGalleryImage>> GetImagesAsync(Item product)
        {
            List<ProductGalleryImage> galleryImages = new();
            int imageIndex = 0;

            // The primary picture comes through the image endpoint, which the tiles have usually already loaded.
            galleryImages.Add(new ProductGalleryImage { Index = imageIndex++, Source = ImageUrl(product), Title = string.IsNullOrWhiteSpace(product.PartNo) ? "Primary" : product.PartNo, IsPrimary = true });

            var request = new JiwaFinancials.Jiwa.JiwaServiceModel.InventoryImageGETManyRequest { InventoryID = product.InventoryID };
            List<JiwaFinancials.Jiwa.JiwaServiceModel.Inventory.InventoryImage>? images = await SendAsync(request);
            if (images != null)
            {
                foreach (var image in images)
                {
                    if (image.FileBinary != null && image.FileBinary.Length > 0)
                    {
                        string source = $"data:{MimeTypeOf(image.PhysicalFileName)};base64,{Convert.ToBase64String(image.FileBinary)}";
                        galleryImages.Add(new ProductGalleryImage { Index = imageIndex++, Source = source, Title = string.IsNullOrWhiteSpace(image.Title) ? $"Image {imageIndex}" : image.Title });
                    }
                }
            }

            // Drop the primary picture if the product has none (the endpoint answers 404).
            if (!await HasPrimaryPictureAsync(product))
            {
                galleryImages.RemoveAll(image => image.IsPrimary);
            }
            return galleryImages;
        }

        private async Task<bool> HasPrimaryPictureAsync(Item product)
        {
            try
            {
                byte[] picture = await Services.ProductImageEndpoint.GetPictureAsync(MemoryCache, product.InventoryID, SessionId ?? string.Empty);
                return picture.Length > 0;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Could not check the picture for {PartNo}", product.PartNo);
                return false;
            }
        }

        private async Task<decimal?> LoadCustomerSpecificPriceAsync(Item product)
        {
            var priceRequest = new JiwaFinancials.Jiwa.JiwaServiceModel.InventoryPriceGETRequest
            {
                InventoryID = product.InventoryID,
                DebtorID = CustomerDebtorID,
                IN_LogicalID = Config.IN_LogicalID,
                Date = DateTime.Today
            };
            var pricing = await SendAsync(priceRequest);
            return pricing?.Price;
        }

        // ---------- Formatting ----------

        private static string ImageUrl(Item item) => "products/image/" + Uri.EscapeDataString(item.InventoryID?.Trim() ?? string.Empty);

        private static bool InStock(Item item) => (item.AvailableStock ?? 0) > 0;

        private static string StockText(Item item)
            => InStock(item) ? $"{Config.FormattedDecimals(item.AvailableStock, item.QuantityDecimalPlaces, true)} in stock" : "Out of stock";

        private static string Price(decimal? value) => Config.LocalCurrency == null ? (value ?? 0).ToString("N2") : Config.FormattedCurrency(value ?? 0, Config.LocalCurrency.RecID);

        private string ProductImageAlt(ProductGalleryImage? image)
        {
            Item? product = SelectedProduct?.Product;
            string description = !string.IsNullOrWhiteSpace(product?.Description) ? product.Description : (product?.PartNo ?? "Product image");
            return image == null || string.IsNullOrWhiteSpace(image.Title) || image.Title == product?.PartNo || image.Title == description
                ? description
                : $"{description} ({image.Title})";
        }

        private static string ProductCategoryPath(Item product)
            => string.Join(" › ", new[] { product.Category1Description, product.Category2Description, product.Category3Description, product.Category4Description, product.Category5Description }
                .Where(category => !string.IsNullOrWhiteSpace(category)).Select(category => category.Trim()));

        private static string MimeTypeOf(string? fileName) => Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            _ => "image/png"
        };

        // ---------- API ----------

        private async Task<QueryResponse<Item>?> QueryAsync(ItemQuery query, CancellationToken cancellationToken = default)
        {
            try
            {
                return await JiwaAPI.GetAsync(query, SessionId, null, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                HandleException(ex);
                return null;
            }
        }

        private async Task<TResponse?> SendAsync<TResponse>(IReturn<TResponse> request) where TResponse : class
        {
            try
            {
                return await JiwaAPI.SendAsync(request, SessionId, null);
            }
            catch (WebServiceException ex) when (ex.StatusCode == 404)
            {
                return null;
            }
            catch (Exception ex)
            {
                HandleException(ex);
                return null;
            }
        }

        private void HandleException(Exception ex)
        {
            if (ex is WebServiceException { StatusCode: 401 })
            {
                WebPortalUserSessionStateContainer.SetWebPortalUserSession(null);
                NoAuthenticationToken();
                return;
            }
            statusMessage = StatusMessage.TextFor(ex, Logger);
        }

        private void NoAuthenticationToken() => NavigationManager.NavigateTo($"User/SignIn?returnUrl={Uri.EscapeDataString(NavigationManager.Uri)}");

        private sealed class ProductData
        {
            public Item Product { get; set; } = default!;
            public List<ProductGalleryImage>? GalleryImages { get; set; }
            public decimal? CustomerSpecificPrice { get; set; }
            public bool CustomerPriceLoaded { get; set; }
        }

        private sealed class ProductGalleryImage
        {
            public int Index { get; set; }
            public string Source { get; set; } = string.Empty;
            public string Title { get; set; } = string.Empty;
            public bool IsPrimary { get; set; }
        }
    }
}
