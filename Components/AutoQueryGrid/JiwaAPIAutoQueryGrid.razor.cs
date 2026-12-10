using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using ServiceStack;
using System.IO;
using Microsoft.JSInterop;
using System.Diagnostics;
using System.Text.RegularExpressions;
using static System.Net.WebRequestMethods;
using ServiceStack.DataAnnotations;
using System.Reflection;
using System.Threading;

namespace JiwaCustomerPortal.Components.AutoQueryGrid
{
    public partial class JiwaAPIAutoQueryGrid<Model, QueryType> where QueryType : ServiceStack.IQuery
    {
        [Inject]
        WebPortalUserSessionStateContainer WebPortalUserSessionStateContainer { get; set; }

        [Parameter]
        public AuthTypes AuthType { get; set; } = AuthTypes.JiwaAPISessionId;
        [Parameter]
        public string? StaffSessionId { get; set; }
        [Inject]
        private Services.StaffLoginAccess StaffLoginAccess { get; set; } = default!;
        [Parameter]
        public IQuery AutoQuery { get; set; }
        [Parameter]
        public bool UseFilters { get; set; } = true;
        [Parameter]
        public bool ShowPageNavigationHeader { get; set; } = true;
        [Parameter]
        public bool ShowPageNavigation { get; set; } = true;
        [Parameter]
        public bool CompactNavigationButtons { get; set; }
        [Parameter]
        public List<string> HiddenColumns { get; set; } = new List<string>();
        [Parameter]
        public Dictionary<string, string> CaptionMaps { get; set; } = new Dictionary<string, string>();  
        [Parameter]
        public bool AddSelectButtonColumn { get; set; } = false;
        [Parameter]
        public EventCallback NoAuthenticationTokenCallbackMethod { get; set; }
        [Parameter]
        public EventCallback<Exception> APIExceptionCallbackMethod { get; set; }
        [Parameter]
        public EventCallback<Model> ItemSelectedCallbackMethod { get; set; }
        [Parameter]
        public Func<List<Model>, Model>? InitialSelectedItemMethod { get; set; }
        [Parameter]
        public Func<JiwaAutoQueryColumn<Model>, RenderFragment> HeaderCellRenderFragmentCallbackMethod { get; set; }
        [Parameter]
        public Func<Model, string, RenderFragment> DataCellRenderFragmentCallbackMethod { get; set; }

        /// <summary>
        /// Message shown inside the table when the query returns no rows (and no search text or column filter is active).
        /// </summary>
        [Parameter]
        public string EmptyText { get; set; } = "Nothing to show yet.";

        /// <summary>
        /// Optional list of AutoQuery request DTO property names (eg: "InvoiceNoContains") the search box above the table writes to.
        /// When null or empty no search box is shown. Only string properties that exist on <typeparamref name="QueryType"/> are used.
        /// AutoQuery combines conditions with AND unless the server-side request DTO is declared as an OR query (the Tables.Or.* queries,
        /// served from /Queries/OR/...), so by default only the FIRST field is searched; set <see cref="SearchFieldsUseOr"/> to search all of them.
        /// </summary>
        [Parameter]
        public List<string>? SearchFields { get; set; }

        /// <summary>
        /// Set to true only when <typeparamref name="QueryType"/> is an OR AutoQuery (eg: Tables.Or.v_Jiwa_Debtor_ListORQuery), so every
        /// field in <see cref="SearchFields"/> is given the search text and the server ORs them. Against a normal (AND) query that would
        /// require every field to contain the text, which is why it defaults to false (first field only).
        /// </summary>
        [Parameter]
        public bool SearchFieldsUseOr { get; set; }

        /// <summary>
        /// Placeholder / accessible name of the search box.
        /// </summary>
        [Parameter]
        public string SearchPlaceholder { get; set; } = "Search";

        /// <summary>
        /// When set, an Export button is shown beside the summary which downloads all rows matching the current filters, search and
        /// sort (up to <see cref="ExportMaxRows"/>) as a CSV file with this name (".csv" is appended if missing).
        /// </summary>
        [Parameter]
        public string? ExportFileName { get; set; }

        /// <summary>
        /// Maximum number of rows the CSV export will fetch.
        /// </summary>
        [Parameter]
        public int ExportMaxRows { get; set; } = 5000;

        private const int SkeletonRowCount = 4;
        private const int ExportPageSize = 500;

        private bool HasSearch => SearchFields != null && SearchFields.Count > 0;
        private bool HasExport => !string.IsNullOrWhiteSpace(ExportFileName);
        private string? SearchText { get; set; }
        private bool ExportInProgress { get; set; }
        private ElementReference TableElement;
        private IJSObjectReference? DataTableModule;

        private IEnumerable<JiwaAutoQueryColumn<Model>> VisibleColumns => Columns.Where(x => !x.IsHidden).OrderBy(x => x.DisplayOrder);

        /// <summary>
        /// Columns (by id) left out of the table when no row on the current page has a value in them (null, blank or zero), so
        /// rarely used columns such as notes don't take space for nothing. The CSV export still has them.
        /// </summary>
        [Parameter]
        public List<string>? HideWhenEmpty { get; set; }

        // The columns drawn in the table: the visible ones, less any HideWhenEmpty column that is empty on this page.
        private IEnumerable<JiwaAutoQueryColumn<Model>> ShownColumns => HideWhenEmpty is not { Count: > 0 } || Response?.Results is not { Count: > 0 } rows
            ? VisibleColumns
            : VisibleColumns.Where(column => !HideWhenEmpty.Contains(column.Id) || rows.Any(row => HasValue(PropertyValue(row, column.Id))));

        private static bool HasValue(object? value) => value switch
        {
            null => false,
            string text => !string.IsNullOrWhiteSpace(text),
            decimal number => number != 0,
            _ => true,
        };

        public List<JiwaAutoQueryColumn<Model>> Columns { get; set; } = new List<JiwaAutoQueryColumn<Model>>();
        private ServiceStack.QueryResponse<Model> Response { get; set; }        
        public Model? SelectedItem { get; set; }
        private int APIRequestInProgressCount = 0;

        // APIRequestInProgress cannot be simply set to true and restored to original state, due to race conditions arising from asynchronous
        // calls - so we use a counter instead, and increment or decrement that - and we look at the APIRequestInProgressCount to determine if a request is currently in progress or not.
        public bool APIRequestInProgress => APIRequestInProgressCount > 0;
        
        [Inject] public IJSRuntime JS { get; set; }
        ElementReference? refResults;

        JiwaAutoQueryColumn<Model> ShowFilterDialogColumn { get; set; }

        private System.Reflection.PropertyInfo[] ModelProperties;
        private System.Reflection.PropertyInfo[] QueryModelProperties;

        private CancellationTokenSource? CancellationTokenSource { get; set; } = new CancellationTokenSource();
        private Dictionary<string, object> ImmutableFilters { get; set; } = new Dictionary<string, object>();

        protected override async Task OnInitializedAsync()
        {
            await base.OnInitializedAsync();
            
            if (AutoQuery == null)
            {
                return;
            }

            List<string> Fields = new List<String>();
            List<string> OrderBys = new List<string>();
            List<string> OrderByDescs = new List<string>();

            if (AutoQuery.Fields != null)
            {
                Fields = AutoQuery.Fields.Split(",").ToList();
            }

            if (AutoQuery.OrderBy != null)
            {
                OrderBys = AutoQuery.OrderBy.Split(",").ToList();
            }

            if (AutoQuery.OrderByDesc != null)
            {
                OrderByDescs = AutoQuery.OrderByDesc.Split(",").ToList();
            }

            ModelProperties = typeof(Model).GetProperties();
            QueryModelProperties = typeof(QueryType).GetProperties();

            // The search fields are owned by the search box, so they are never treated as immutable filters. If the caller's AutoQuery
            // instance already has a search value (eg: the component was re-created when switching tabs), restore it into the search box.
            if (HasSearch)
            {
                foreach (string searchField in SearchFields)
                {
                    PropertyInfo? searchProperty = SearchProperty(searchField);
                    if (searchProperty?.GetValue(AutoQuery) is string existingSearchText && !string.IsNullOrWhiteSpace(existingSearchText))
                    {
                        SearchText = existingSearchText;
                        break;
                    }
                }
            }

            if (ModelProperties != null)
            {
                if (Fields != null && Fields.Count > 0)
                {
                    // if the user provided the comma separated Fields property, then they don't want to see all the columns, just the ones they provided - and in the order they provided them                

                    foreach (string fieldName in Fields)
                    {
                        System.Reflection.PropertyInfo propertyInfo = ModelProperties.FirstOrDefault(x => x.Name == fieldName);
                        if (propertyInfo != null)
                        {
                            string caption = null;
                            CaptionMaps.TryGetValue(fieldName, out caption);
                            JiwaAutoQueryColumn<Model> column = new JiwaAutoQueryColumn<Model>(fieldName) { Caption = (caption ?? fieldName), IsHidden = HiddenColumns.Contains(fieldName), ColumnDataType = propertyInfo.PropertyType };
                            if (OrderBys.Contains(column.Id))
                            {
                                column.SortOrder = JiwaAutoQueryColumn<Model>.SortOrders.Ascending;
                            }
                            else if (OrderByDescs.Contains(column.Id))
                            {
                                column.SortOrder = JiwaAutoQueryColumn<Model>.SortOrders.Descending;
                            }

                            column.DisplayOrder = Columns.Count + 1;
                            Columns.Add(column);
                        }
                    }
                }
                else
                {
                    foreach (System.Reflection.PropertyInfo propertyInfo in ModelProperties)
                    {
                        string caption = null;
                        CaptionMaps.TryGetValue(propertyInfo.Name, out caption);
                        JiwaAutoQueryColumn<Model> column = new JiwaAutoQueryColumn<Model>(propertyInfo.Name) { Caption = (caption ?? propertyInfo.Name), IsHidden = HiddenColumns.Contains(propertyInfo.Name), ColumnDataType = propertyInfo.PropertyType };
                        if (OrderBys.Contains(column.Id))
                        {
                            column.SortOrder = JiwaAutoQueryColumn<Model>.SortOrders.Ascending;
                        }
                        else if (OrderByDescs.Contains(column.Id))
                        {
                            column.SortOrder = JiwaAutoQueryColumn<Model>.SortOrders.Descending;
                        }

                        column.DisplayOrder = Columns.Count + 1;
                        Columns.Add(column);
                    }
                }                
            }

            // Autoquery query models have property names which start with the model property name,
            // so if the model has a column named "OrderNo" and it's a string, then the following properties are present in the autoquery model
            //  public virtual string OrderNo { get; set; }
            //  public virtual string OrderNoStartsWith { get; set; }
            //  public virtual string OrderNoEndsWith { get; set; }
            //  public virtual string OrderNoContains { get; set; }
            //  public virtual string OrderNoLike { get; set; }
            //  public virtual string[] OrderNoBetween { get; set; }
            //  public virtual string[] OrderNoIn { get; set; }
            //
            // Each of the filters for each column can be one of these properties.
            
            foreach (JiwaAutoQueryColumn<Model> column in Columns)
            {
                foreach (System.Reflection.PropertyInfo queryPropertyInfo in QueryModelProperties)
                {
                    if (queryPropertyInfo.Name.StartsWith(column.Id))
                    {
                        // Properties already set which are filters we store away now, because when we execute we clear and re-add filters
                        object value = AutoQuery.GetType().GetProperty(queryPropertyInfo.Name).GetValue(AutoQuery, null);
                        if (value != null && !(HasSearch && SearchFields.Contains(queryPropertyInfo.Name)))
                        {
                            // indexer rather than Add: a property can start with more than one column id (eg: InvoiceNo and InvoiceNoDashHistoryNo)
                            ImmutableFilters[queryPropertyInfo.Name] = value;
                        }

                        JiwaAutoQueryColumnFilterOperator queryColumnFilterOperator = new JiwaAutoQueryColumnFilterOperator();
                        queryColumnFilterOperator.QueryModelProperty = queryPropertyInfo.Name;
                        // remove the property name and put a space before each capitalised letter,
                        // so OrderNoEndsWith becomes Ends With
                        queryColumnFilterOperator.DisplayValue = Regex.Replace(queryColumnFilterOperator.QueryModelProperty.Replace(column.Id, ""), "([a-z])([A-Z])", "$1 $2");
                        if (queryColumnFilterOperator.DisplayValue.IsEmpty())
                        {
                            queryColumnFilterOperator.DisplayValue = "Equals";
                        }
                        column.FilterOperators.Add(queryColumnFilterOperator);
                    }
                }
            }

            if (AutoQuery.Skip == null)
            {
                AutoQuery.Skip = 0;
            }

            if (AutoQuery.Take == null)
            {
                AutoQuery.Take = 100;
            }            

            await ExecuteAutoQuery();

            if (InitialSelectedItemMethod is not null && Response is not null)
            {
                SelectedItem = InitialSelectedItemMethod.Invoke(Response.Results);
                await ItemSelectedCallbackMethod.InvokeAsync(SelectedItem);
            }
        }

        public void Dispose()
        {
            CancellationTokenSource?.Cancel();
            CancellationTokenSource?.Dispose();
            if (DataTableModule != null)
            {
                // fire and forget - the circuit may already be gone, so observe and ignore any failure
                _ = DataTableModule.DisposeAsync().AsTask().ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
                DataTableModule = null;
            }
        }

        protected override async Task OnAfterRenderAsync(bool firstRender)
        {
            await base.OnAfterRenderAsync(firstRender);

            // Cells built by DataCellRenderFragmentCallbackMethod return their own <td> markup without a data-label, so copy the column
            // captions onto them for the narrow-screen card layout. Default cells already carry data-label from the server.
            if (DataCellRenderFragmentCallbackMethod == null || Response == null)
            {
                return;
            }

            try
            {
                DataTableModule ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/data-table.js");
                await DataTableModule.InvokeVoidAsync("labelCells", TableElement);
            }
            catch (JSDisconnectedException)
            {
                // circuit gone - nothing to do
            }
            catch (JSException)
            {
                // labels are cosmetic; never break the grid over them
            }
            catch (TaskCanceledException)
            {
            }
        }

        private PropertyInfo? SearchProperty(string propertyName)
        {
            PropertyInfo? propertyInfo = QueryModelProperties?.FirstOrDefault(x => x.Name == propertyName);
            return (propertyInfo != null && propertyInfo.PropertyType == typeof(string) && propertyInfo.CanWrite) ? propertyInfo : null;
        }

        /// <summary>
        /// Writes the search box text into the AutoQuery search properties. Must run after the column filters are applied, because
        /// applying filters nulls every query property that starts with a column name (which includes eg: InvoiceNoContains).
        /// </summary>
        private void ApplySearch()
        {
            if (!HasSearch)
            {
                return;
            }

            string? searchValue = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim();
            IEnumerable<string> fields = SearchFieldsUseOr ? SearchFields : SearchFields.Take(1);
            foreach (string field in fields)
            {
                SearchProperty(field)?.SetValue(AutoQuery, searchValue);
            }
        }

        private async Task OnSearchTextChanged(string? value)
        {
            // FluentTextInput (Immediate, ImmediateDelay=300) already debounces on the client
            if (string.Equals(value ?? string.Empty, SearchText ?? string.Empty, StringComparison.Ordinal))
            {
                return;
            }

            SearchText = value;
            if (AutoQuery == null)
            {
                return;
            }

            // new result set, so go back to the first page
            AutoQuery.Skip = 0;
            await ExecuteAutoQuery();
        }

        private string EmptyStateMessage()
        {
            bool isNarrowed = !string.IsNullOrWhiteSpace(SearchText) || Columns.Any(x => x.Filters?.Count > 0);
            return isNarrowed ? "Nothing matches your search or filters." : EmptyText;
        }

        private string CaptionFor(string columnId)
        {
            return Columns.FirstOrDefault(x => x.Id == columnId)?.Caption ?? columnId;
        }

        private static string SkeletonWidth(int row, int column)
        {
            // vary the bar widths a little so the placeholder looks like text rather than a striped block
            int[] widths = { 80, 60, 70, 90, 50 };
            return $"{widths[(row + column) % widths.Length]}%";
        }

        /// <summary>
        /// Resolves the session id or API key for the current AuthType. Returns false (after invoking the relevant callback or
        /// navigating to sign in) if the request must not be made.
        /// </summary>
        private async Task<(bool ok, string? sessionId, string? jiwaAPIKey)> ResolveAuthAsync()
        {
            string? jiwaAPIKey = null;
            string? sessionId = null;

            if (AuthType == AuthTypes.JiwaAPISessionId)
            {
                if (!string.IsNullOrWhiteSpace(StaffSessionId))
                {
                    if (!Config.AllowStaffLogin || !StaffLoginAccess.IsAllowed)
                    {
                        var exception = new UnauthorizedAccessException(Services.StaffLoginWhitelist.DenialMessage);
                        if (APIExceptionCallbackMethod.HasDelegate)
                            await APIExceptionCallbackMethod.InvokeAsync(exception);
                        else
                            throw exception;
                        return (false, null, null);
                    }
                    sessionId = StaffSessionId;
                }
                else
                {
                    sessionId = WebPortalUserSessionStateContainer.WebPortalUserSession?.Id;
                }
                if (string.IsNullOrWhiteSpace(sessionId))
                {
                    // not authenticated - no token found in session storage
                    if (NoAuthenticationTokenCallbackMethod.HasDelegate)
                    {
                        await NoAuthenticationTokenCallbackMethod.InvokeAsync();
                    }
                    else
                    {
                        NavigationManager.NavigateTo("User/SignIn");
                    }
                    return (false, null, null);
                }
            }
            else
            {
                jiwaAPIKey = Config.JiwaAPIKey;
            }

            return (true, sessionId, jiwaAPIKey);
        }

        public async Task ExecuteAutoQuery(CancellationToken cancellationToken = default)
        {
            if (cancellationToken == default)
            {
                // create our own cancellation token
                try
                {
                    CancellationTokenSource?.Cancel();
                    CancellationTokenSource?.Dispose();
                }
                catch (ObjectDisposedException)
                {
                    // swallow if already disposed - we don't care
                }

                CancellationTokenSource = new CancellationTokenSource();
                cancellationToken = CancellationTokenSource.Token;
            }

            (bool authOK, string? sessionId, string? jiwaAPIKey) = await ResolveAuthAsync();
            if (!authOK)
            {
                return;
            }

            if (AutoQuery.Include == null || !AutoQuery.Include.Contains("Total"))
            {
                // we need the total for pagination, so add that
                if (!string.IsNullOrEmpty(AutoQuery.Include))
                {
                    AutoQuery.Include += ",Total";
                }
                else
                {
                    AutoQuery.Include = "Total";
                }
            }

            // Sorting
            string orderByAscending = string.Join(",", Columns.Where(p => p.SortOrder != null && p.SortOrder == JiwaAutoQueryColumn<Model>.SortOrders.Ascending).Select(p => p.Id));
            string orderByDescending = string.Join(",", Columns.Where(p => p.SortOrder != null && p.SortOrder == JiwaAutoQueryColumn<Model>.SortOrders.Descending).Select(p => "-" + p.Id));
            AutoQuery.OrderBy = string.Join(",", orderByAscending, orderByDescending);

            // Filters
            if (UseFilters)
            {
                foreach (JiwaAutoQueryColumn<Model> column in Columns)
                {
                    // Set initial value to null for all properties which start with a column name
                    // So OrderNo, OrderNoContains, OrderNoStartsWith and so on are all nulled first
                    // We need to null them first or else once we apply a filter it will stay there set in the AutoQuery property until we set it to something else.
                    foreach (System.Reflection.PropertyInfo propertyInfo in QueryModelProperties.Where(x => x.Name.StartsWith(column.Id)))
                    {
                        propertyInfo.SetValue(AutoQuery, null, null);
                        object value = null;
                        ImmutableFilters.TryGetValue(propertyInfo.Name, out value);
                        if (value != null)
                        {
                            propertyInfo.SetValue(AutoQuery, value, null);
                        }
                    }

                    // Now set values corresponding to the selected filters
                    foreach (JiwaAutoQueryColumnFilter filter in column.Filters)
                    {
                        System.Reflection.PropertyInfo propertyInfo = AutoQuery.GetType().GetProperty(filter.FilterOperator.QueryModelProperty);
                        if (propertyInfo != null)
                        {
                            Type dataType = column.ColumnDataType;
                            if (dataType.IsGenericType && dataType.GetGenericTypeDefinition() == typeof(Nullable<>))
                            {
                                dataType = Nullable.GetUnderlyingType(dataType);
                            }

                            if (dataType == typeof(string))
                            {
                                propertyInfo.SetValue(AutoQuery, filter.FilterValue, null);
                            }
                            else if (dataType == typeof(decimal))
                            {
                                decimal value = 0;
                                if (decimal.TryParse(filter.FilterValue, out value))
                                {
                                    propertyInfo.SetValue(AutoQuery, value, null);
                                }

                            }
                            else if (dataType == typeof(int))
                            {
                                int value = 0;
                                if (int.TryParse(filter.FilterValue, out value))
                                {
                                    propertyInfo.SetValue(AutoQuery, value, null);
                                }

                            }
                            else if (dataType == typeof(bool))
                            {
                                bool value = false;
                                if (bool.TryParse(filter.FilterValue, out value))
                                {
                                    propertyInfo.SetValue(AutoQuery, value, null);
                                }

                            }
                            else if (dataType == typeof(DateTime))
                            {
                                DateTime value = DateTime.Now;
                                if (DateTime.TryParse(filter.FilterValue, out value))
                                {
                                    propertyInfo.SetValue(AutoQuery, value, null);
                                }
                            }
                        }
                    }
                }
            }

            // Search box - after the filters, which null every property starting with a column name
            ApplySearch();

            APIRequestInProgressCount++;
            // Signal the page has changed so the spinner starts animating
            await InvokeAsync(StateHasChanged);

            try
            {
                if (AuthType == AuthTypes.JiwaAPIKey)
                {
                    Response = await JiwaAPI.GetAsync<QueryResponse<Model>>(AutoQuery, jiwaAPIKey: jiwaAPIKey, cancellationToken: cancellationToken);
                }
                else
                {
                    Response = await JiwaAPI.GetAsync<QueryResponse<Model>>(AutoQuery, jiwaAPISessionId: sessionId, cancellationToken: cancellationToken);
                }
            }
            catch(OperationCanceledException)
            {
                //swallow
            }
            catch (Exception ex)
            {
                if (APIExceptionCallbackMethod.HasDelegate)
                {
                    await APIExceptionCallbackMethod.InvokeAsync(ex);
                }
                else
                {
                    throw;
                }
            }
            finally
            {
                APIRequestInProgressCount--;
            }

            // Signal the page has changed again, as many properties of the AutoQuery response are used to render the page
            await InvokeAsync(StateHasChanged);
        }

        public T PropertyValue<T>(Model item, string propertyName)
        {
            return (T)PropertyValue(item, propertyName);
        }

        public object PropertyValue(Model item, string propertyName)
        {
            return item.GetType().GetProperty(propertyName).GetValue(item, null);
        }
        #region "CSV export"

        private string? ExportMessage { get; set; }

        /// <summary>
        /// Fetches every row matching the current filters, search and sort (paging through the API, capped at ExportMaxRows)
        /// and downloads them as a CSV of the visible columns, using the column captions as the header row.
        /// </summary>
        private async Task ExportCsvAsync()
        {
            if (AutoQuery == null || ExportInProgress)
            {
                return;
            }

            (bool authOK, string? sessionId, string? jiwaAPIKey) = await ResolveAuthAsync();
            if (!authOK)
            {
                return;
            }

            ExportInProgress = true;
            ExportMessage = null;
            await InvokeAsync(StateHasChanged);

            try
            {
                // Work on a copy so the visible page (Skip/Take) is untouched. The live AutoQuery already carries the current
                // filters, search and OrderBy, because ExecuteAutoQuery writes them into it before every request.
                IQuery exportQuery = CopyQuery(AutoQuery);
                List<Model> rows = new List<Model>();
                int total = 0;
                int skip = 0;

                while (rows.Count < ExportMaxRows)
                {
                    exportQuery.Skip = skip;
                    exportQuery.Take = Math.Min(ExportPageSize, ExportMaxRows - rows.Count);

                    QueryResponse<Model> page = AuthType == AuthTypes.JiwaAPIKey
                        ? await JiwaAPI.GetAsync<QueryResponse<Model>>(exportQuery, jiwaAPIKey: jiwaAPIKey)
                        : await JiwaAPI.GetAsync<QueryResponse<Model>>(exportQuery, jiwaAPISessionId: sessionId);

                    if (page?.Results == null || page.Results.Count == 0)
                    {
                        break;
                    }

                    rows.AddRange(page.Results);
                    total = page.Total;
                    // advance by what was actually returned, in case the server caps Take below what we asked for
                    skip += page.Results.Count;
                    if (skip >= total)
                    {
                        break;
                    }
                }

                if (total > rows.Count)
                {
                    ExportMessage = $"Exported the first {rows.Count:N0} of {total:N0} rows.";
                }

                byte[] csv = BuildCsv(rows);
                string fileName = ExportFileName!.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? ExportFileName : ExportFileName + ".csv";

                using MemoryStream stream = new MemoryStream(csv);
                using DotNetStreamReference streamReference = new DotNetStreamReference(stream);
                await using IJSObjectReference downloadModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/download.js");
                await downloadModule.InvokeVoidAsync("downloadFileFromStream", fileName, "text/csv;charset=utf-8", streamReference);
            }
            catch (JSDisconnectedException)
            {
                // circuit gone
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (APIExceptionCallbackMethod.HasDelegate)
                {
                    await APIExceptionCallbackMethod.InvokeAsync(ex);
                }
                else
                {
                    throw;
                }
            }
            finally
            {
                ExportInProgress = false;
                await InvokeAsync(StateHasChanged);
            }
        }

        private static IQuery CopyQuery(IQuery source)
        {
            // shallow copy of every public read/write property (filters, Fields, OrderBy, Include, Meta...)
            Type queryType = source.GetType();
            IQuery copy = (IQuery)Activator.CreateInstance(queryType)!;
            foreach (PropertyInfo propertyInfo in queryType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (propertyInfo.CanRead && propertyInfo.CanWrite && propertyInfo.GetIndexParameters().Length == 0)
                {
                    propertyInfo.SetValue(copy, propertyInfo.GetValue(source));
                }
            }
            return copy;
        }

        private byte[] BuildCsv(List<Model> rows)
        {
            List<JiwaAutoQueryColumn<Model>> columns = VisibleColumns.ToList();
            System.Text.StringBuilder csv = new System.Text.StringBuilder();

            csv.Append(string.Join(",", columns.Select(c => CsvField(c.Caption))));
            csv.Append("\r\n");

            foreach (Model row in rows)
            {
                csv.Append(string.Join(",", columns.Select(c => CsvField(CsvValue(PropertyValue(row, c.Id))))));
                csv.Append("\r\n");
            }

            // UTF-8 with BOM so Excel detects the encoding
            return System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        }

        private string CsvValue(object? value)
        {
            System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
            switch (value)
            {
                case null:
                    return string.Empty;
                case DateTime dateTime:
                    // same date-only display as the grid; invariant so the "/" separator is literal
                    return dateTime.Date.ToString(BrowserService.DateFormat, invariant);
                case DateTimeOffset dateTimeOffset:
                    return dateTimeOffset.Date.ToString(BrowserService.DateFormat, invariant);
                case bool boolean:
                    return boolean ? "Yes" : "No";
                case decimal or double or float or int or long or short or byte:
                    // plain number, no currency symbol or thousands separator, so spreadsheets can sum it
                    return ((IFormattable)value).ToString(null, invariant);
                case string text:
                    // guard against spreadsheet formula injection for text that starts with a formula character
                    if (text.Length > 0 && "=+-@\t\r".IndexOf(text[0]) >= 0)
                    {
                        return "'" + text;
                    }
                    return text;
                default:
                    return Convert.ToString(value, invariant) ?? string.Empty;
            }
        }

        /// <summary>
        /// Quotes a field per RFC 4180: wrap in double quotes when it contains a comma, quote, CR or LF (or leading/trailing
        /// whitespace), doubling any embedded quotes.
        /// </summary>
        private static string CsvField(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            bool needsQuotes = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 || char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]);
            return needsQuotes ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }

        #endregion

        #region "Pagination stuff"

        public int RecordCount()
        {
            if (Response != null)
            {
                return (int)Response.Total;
            }
            else
            {
                return 0;
            }
        }

        public int FirstRecordNumber()
        {
            if (AutoQuery?.Skip != null)
            {
                return (int)AutoQuery.Skip + 1;
            }
            else
            {
                return 0;
            }
        }

        public int LastRecordNumber()
        {
            if (Response == null)
            {
                return 0;
            }
            else
            {
                if (AutoQuery.Skip != null)
                {
                    return ((int)AutoQuery.Skip + (int)AutoQuery.Take > Response.Total) ? Response.Total : (int)AutoQuery.Skip + (int)AutoQuery.Take;
                }
                else
                {
                    return 0;
                }
            }
        }

        public int CurrentPageDisplayNumber()
        {
            return CurrentPageNumber() + 1;
        }

        public int CurrentPageNumber()
        {
            if (AutoQuery?.Skip != null)
            {
                return (int)AutoQuery.Skip / (int)AutoQuery.Take;
            }
            else
            {
                return 0;
            }
        }

        public int PageDisplayCount()
        {
            return PageCount() + 1;
        }

        public int PageCount()
        {
            if (Response != null)
            {
                return (Response.Total - 1) / (int)AutoQuery.Take;
            }
            else
            {
                return 0;
            }
        }

        public bool TakePreviousDisbled()
        {
            return (CurrentPageNumber() == 0);
        }

        public bool TakeNextDisbled()
        {
            return (CurrentPageNumber() == PageCount());
        }

        public async void OnTakeNextClick()
        {
            if (AutoQuery.Skip == null)
            {
                AutoQuery.Skip = 0;
            }
            AutoQuery.Skip += AutoQuery.Take;

            if (AutoQuery.Skip > Response.Total)
            {
                AutoQuery.Skip = Response.Total - AutoQuery.Take;
            }

            await ExecuteAutoQuery();
        }

        public async void OnTakePreviousClick()
        {
            AutoQuery.Skip -= AutoQuery.Take;

            if (AutoQuery.Skip < 0)
            {
                AutoQuery.Skip = 0;
            }

            await ExecuteAutoQuery();
        }

        public async void OnPageBlockClick(int pageNumberBlock)
        {
            AutoQuery.Skip = AutoQuery.Take * pageNumberBlock;
            await ExecuteAutoQuery();
        }
        #endregion

        public Task OnColumnHeaderClick(JiwaAutoQueryColumn<Model> column)
        {
            ShowFilterDialogColumn = column;
        
    return Task.CompletedTask;
}

        public async void FilterClosed(bool resultOK)
        {
            if (resultOK)
            {
                // Need to reset the skip when filters change, because we have a new record set so current record pointers are invalid otherwise pagination doesn't work right
                AutoQuery.Skip = 0;
                await ExecuteAutoQuery();
            }

            ShowFilterDialogColumn = null;
            await InvokeAsync(StateHasChanged);
        }

        private static string? AriaSort(JiwaAutoQueryColumn<Model> column) => column.SortOrder switch
        {
            JiwaAutoQueryColumn<Model>.SortOrders.Ascending => "ascending",
            JiwaAutoQueryColumn<Model>.SortOrders.Descending => "descending",
            _ => null
        };

        // Rows select on click when the page listens for selection and there's no Select button to do it; those rows also take
        // keyboard focus and select with Enter.
        private bool RowsSelectable => ItemSelectedCallbackMethod.HasDelegate && !AddSelectButtonColumn;

        private void OnRowKeyDown(KeyboardEventArgs e, Model item)
        {
            if (RowsSelectable && e.Key == "Enter")
            {
                OnRowClick(item);
            }
        }

        public string RowClass(Model item)
        {
            string classes = RowsSelectable ? "clickable" : "";
            if (SelectedItem != null && SelectedItem.Equals(item))
            {
                classes += " selected clickable";
            }

            return classes.Trim();
        }
       
        public async void OnSelectItem(Model item)
        {
            SelectedItem = item;
            if (ItemSelectedCallbackMethod.HasDelegate)
            {
                await ItemSelectedCallbackMethod.InvokeAsync(item);
            }
        }

        public void OnRowClick(Model item)
        {
            if (AddSelectButtonColumn)
            {
                // We don't use OnSelectItem if the button is present, otherwise the ItemSelectedCallbackMethod gets invoked twice - once for
                // the row click and once for the button click
                // So we simply set the SelectedItem
                SelectedItem = item;
            }
            else
            {
                // if there is no select button column, then clicking the row itself selects the item
                OnSelectItem(item);
            }
        }
    }
}
