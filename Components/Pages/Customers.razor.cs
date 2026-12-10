using JiwaFinancials.Jiwa.JiwaServiceModel;
using Microsoft.JSInterop;
using ServiceStack;

namespace JiwaCustomerPortal.Components.Pages
{
    // Staff only: find a customer, then open their records (/Customers/{AccountNo}/Orders and so on) or view the portal as them.
    // The selected customer is in the address (/Customers/{AccountNo}), so Back from their records returns to them.
    public partial class Customers
    {
        [Microsoft.AspNetCore.Components.Inject] private ILogger<Customers> Logger { get; set; } = default!;

        [Microsoft.AspNetCore.Components.Parameter] public string? AccountNo { get; set; }

        private int APIRequestInProgressCount;
        private bool APIRequestInProgress => APIRequestInProgressCount > 0;
        private string? statusMessage;
        private JiwaFinancials.Jiwa.JiwaServiceModel.Debtors.Debtor? Debtor;
        private bool isStaff;
        private string? loadedAccountNo;

        protected override async Task OnInitializedAsync()
        {
            await WebPortalUserSessionStateContainer.LoadAsync();
            isStaff = WebPortalUserSessionStateContainer.IsStaff;
            if (!isStaff)
            {
                NoAuthenticationToken();
                return;
            }

            // With no customer in the address, show the customer being viewed as, if any.
            string? viewingDebtorID = WebPortalUserSessionStateContainer.ViewingDebtorID;
            if (string.IsNullOrEmpty(AccountNo) && !string.IsNullOrEmpty(viewingDebtorID))
            {
                Debtor = await SendToAPI(new DebtorGETRequest { DebtorID = viewingDebtorID });
            }

            // Coming back to a customer (eg from one of their orders): open the list at the page that holds them.
            if (!string.IsNullOrWhiteSpace(AccountNo))
            {
                customerSkip = await PageStartForAsync(AccountNo.Trim());
            }

            await LoadCustomersAsync();

            // Nothing chosen yet: start with the first customer in the list.
            if (string.IsNullOrEmpty(AccountNo) && Debtor == null && customers.Count > 0)
            {
                await ItemSelected(customers[0], false);
            }
        }

        #region Customer list
        private const int PageSize = 15;
        private List<JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListOR> customers = new();
        private int customerTotal;
        private int customerSkip;
        private string? searchText;
        private string sortBy = "AccountNo";
        private bool listLoading;
        private int listRequestNo;
        private Microsoft.AspNetCore.Components.ElementReference detailHeading;

        // One OR query: account no. or name contains the search text. With no search the list needs a condition that is
        // always true, because an OR query with no conditions returns nothing.
        private async Task LoadCustomersAsync()
        {
            int requestNo = ++listRequestNo;
            string? search = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
            var query = new JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListORQuery
            {
                Fields = "DebtorID,AccountNo,Name,Address3,CurrentBalance,AccountOnHold",
                OrderBy = sortBy == "AccountNo" ? "AccountNo" : $"{sortBy},AccountNo",
                Skip = customerSkip,
                Take = PageSize,
                Include = "Total",
                AccountNoContains = search,
                NameContains = search,
                LastSavedDateTimeGreaterThan = search == null ? new DateTimeOffset(1800, 1, 1, 0, 0, 0, TimeSpan.Zero) : null,
            };

            listLoading = true;
            try
            {
                var response = await JiwaAPI.GetAsync(query, WebPortalUserSessionStateContainer.WebPortalUserSession?.Id, null);
                if (requestNo != listRequestNo)
                {
                    return; // a newer search or page has been asked for
                }
                customers = response.Results ?? new();
                customerTotal = response.Total;
            }
            catch (Exception ex)
            {
                APIException(ex);
            }
            finally
            {
                if (requestNo == listRequestNo)
                {
                    listLoading = false;
                }
            }
        }

        // The first row of the list page holding this account no., in the default order (by account no., no search): the
        // number of accounts up to and including it gives its position.
        private async Task<int> PageStartForAsync(string accountNo)
        {
            var query = new JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListORQuery
            {
                Fields = "DebtorID",
                AccountNoBetween = ["", accountNo],
                Take = 1,
                Include = "Total",
            };
            try
            {
                var response = await JiwaAPI.GetAsync(query, WebPortalUserSessionStateContainer.WebPortalUserSession?.Id, null);
                return Math.Max(0, response.Total - 1) / PageSize * PageSize;
            }
            catch (Exception)
            {
                return 0; // only a convenience: the first page still works
            }
        }

        private Task SearchChanged()
        {
            customerSkip = 0;
            return LoadCustomersAsync();
        }

        private Task SortChanged(Microsoft.AspNetCore.Components.ChangeEventArgs e)
        {
            sortBy = e.Value?.ToString() ?? "AccountNo";
            customerSkip = 0;
            return LoadCustomersAsync();
        }

        private Task ChangePage(int direction)
        {
            customerSkip = Math.Max(0, customerSkip + direction * PageSize);
            return LoadCustomersAsync();
        }

        private string AddressText => Debtor == null ? "" :
            string.Join(", ", new[] { Debtor.Address1, Debtor.Address2, Debtor.Address3, Debtor.Address4, Debtor.Postcode }
                .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())) is { Length: > 0 } address ? address : "—";

        private string ContactsText => (Debtor?.ContactNames?.Count ?? 0) switch
        {
            0 => "No contacts yet",
            1 => "1 contact",
            int count => $"{count} contacts",
        };
        #endregion

        // The same page serves /Customers and /Customers/{AccountNo}, so choosing another customer only changes this parameter.
        protected override async Task OnParametersSetAsync()
        {
            if (!isStaff || string.IsNullOrEmpty(AccountNo) || string.Equals(AccountNo, loadedAccountNo, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            loadedAccountNo = AccountNo;

            if (string.Equals(Debtor?.AccountNo?.Trim(), AccountNo.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var query = new JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListORQuery { AccountNo = AccountNo, Fields = "DebtorID,AccountNo", Take = 2 };
            APIRequestInProgressCount++;
            try
            {
                QueryResponse<JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListOR> matches = await JiwaAPI.GetAsync(query, WebPortalUserSessionStateContainer.WebPortalUserSession?.Id, null);
                string? debtorID = matches.Results?.FirstOrDefault(d => string.Equals(d.AccountNo?.Trim(), AccountNo.Trim(), StringComparison.OrdinalIgnoreCase))?.DebtorID;
                Debtor = debtorID == null ? null : await SendToAPI(new DebtorGETRequest { DebtorID = debtorID });
                if (debtorID == null)
                {
                    statusMessage = $"No customer has account number {AccountNo}.";
                }
            }
            catch (Exception ex)
            {
                APIException(ex);
            }
            finally
            {
                APIRequestInProgressCount--;
            }
        }

        private async Task ItemSelected(JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListOR item, bool chosenByUser)
        {
            if (item != null)
            {
                statusMessage = null;
                Debtor = await SendToAPI(new DebtorGETRequest { DebtorID = item.DebtorID });
                if (Debtor != null)
                {
                    // Only the address bar changes, so Back from their records returns here. NavigateTo would render the page
                    // again and reload the list (losing the search and page).
                    loadedAccountNo = Debtor.AccountNo;
                    await JSRuntime.InvokeVoidAsync("history.replaceState", null, "", CustomerPath);

                    scrollToDetail = chosenByUser;
                }
            }
        }

        private bool scrollToDetail;

        // On narrow screens the customer is below the list: bring it into view once shown (no scroll when already visible).
        protected override async Task OnAfterRenderAsync(bool firstRender)
        {
            if (scrollToDetail && Debtor != null)
            {
                scrollToDetail = false;
                try
                {
                    IJSObjectReference module = await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/scrollIntoView.js");
                    await module.InvokeVoidAsync("scrollIntoViewIfNeeded", detailHeading);
                }
                catch (JSException)
                {
                    // only a convenience
                }
            }
        }

        // The ticket is bound to this staff member and lasts two minutes; the browser posts it so the server can set the cookie.
        private async Task ViewAs(string returnUrl)
        {
            string? staffID = WebPortalUserSessionStateContainer.WebPortalUserSession?.JiwaStaffID;
            if (Debtor == null || string.IsNullOrEmpty(staffID))
            {
                return;
            }

            string ticket = ViewAsTicketProtector.Protect(staffID, Debtor.DebtorID, returnUrl);
            IJSObjectReference module = await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/portalAuthentication.js");
            await module.InvokeVoidAsync("postTicket", "/account/view-as", ticket);
        }

        // The page's own address: the address bar is updated without telling NavigationManager when a customer is chosen.
        private string CustomerPath => Debtor == null ? "/Customers" : Customer.StaffCustomerPath.For(Debtor.AccountNo);

        private void CreateQuote()
            => NavigationManager.NavigateTo($"/SalesQuote/NULL/?CreateForDebtorID={Debtor!.DebtorID}&returnUrl={Uri.EscapeDataString(CustomerPath)}");

        private void CreateSalesOrder()
            => NavigationManager.NavigateTo($"/SalesOrder/NULL/?CreateForDebtorID={Debtor!.DebtorID}&returnUrl={Uri.EscapeDataString(CustomerPath)}");

        public void NoAuthenticationToken()
            => NavigationManager.NavigateTo($"User/SignIn?returnUrl={Uri.EscapeDataString(CustomerPath)}");

        public void APIException(Exception ex)
        {
            if (ex is WebServiceException { StatusCode: 401 })
            {
                WebPortalUserSessionStateContainer.SetWebPortalUserSession(null);
                NoAuthenticationToken();
            }
            else
            {
                statusMessage = StatusMessage.TextFor(ex, Logger);
            }
        }

        private async Task<TResponse?> SendToAPI<TResponse>(IReturn<TResponse> requestDTO)
        {
            APIRequestInProgressCount++;
            try
            {
                return await JiwaAPI.SendAsync(requestDTO, WebPortalUserSessionStateContainer.WebPortalUserSession?.Id, null);
            }
            catch (Exception ex)
            {
                APIException(ex);
            }
            finally
            {
                APIRequestInProgressCount--;
            }

            return default;
        }
    }
}
