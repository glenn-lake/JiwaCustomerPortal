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
        }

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

        private async Task ItemSelected(JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListOR item)
        {
            if (item != null)
            {
                statusMessage = null;
                Debtor = await SendToAPI(new DebtorGETRequest { DebtorID = item.DebtorID });
                if (Debtor != null)
                {
                    // Only the address bar changes, so Back from their records returns here. NavigateTo would render the page
                    // again: the list would reload (losing the search) and select its first row.
                    loadedAccountNo = Debtor.AccountNo;
                    await JSRuntime.InvokeVoidAsync("history.replaceState", null, "", CustomerPath);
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
