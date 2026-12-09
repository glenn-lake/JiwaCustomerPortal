using JiwaFinancials.Jiwa.JiwaServiceModel;
using Microsoft.JSInterop;
using ServiceStack;

namespace JiwaCustomerPortal.Components.Pages
{
    // Staff only: find a customer and view the portal as them. The customer pages (Orders, Quotes, Billing, Account) then show
    // that customer until staff end it from the banner.
    public partial class Customers
    {
        [Microsoft.AspNetCore.Components.Inject] private ILogger<Customers> Logger { get; set; } = default!;

        private int APIRequestInProgressCount;
        private bool APIRequestInProgress => APIRequestInProgressCount > 0;
        private string? statusMessage;
        private JiwaFinancials.Jiwa.JiwaServiceModel.Debtors.Debtor? Debtor;

        protected override async Task OnInitializedAsync()
        {
            await WebPortalUserSessionStateContainer.LoadAsync();
            if (!WebPortalUserSessionStateContainer.IsStaff)
            {
                NoAuthenticationToken();
                return;
            }

            // Show the customer already being viewed, if any.
            string? viewingDebtorID = WebPortalUserSessionStateContainer.ViewingDebtorID;
            if (!string.IsNullOrEmpty(viewingDebtorID))
            {
                Debtor = await SendToAPI(new DebtorGETRequest { DebtorID = viewingDebtorID });
            }
        }

        private async Task ItemSelected(JiwaFinancials.Jiwa.JiwaServiceModel.Tables.Or.v_Jiwa_Debtor_ListOR item)
        {
            if (item != null)
            {
                Debtor = await SendToAPI(new DebtorGETRequest { DebtorID = item.DebtorID });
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

        private void CreateQuote()
            => NavigationManager.NavigateTo($"/SalesQuote/NULL/?CreateForDebtorID={Debtor!.DebtorID}&returnUrl={Uri.EscapeDataString(NavigationManager.Uri)}");

        private void CreateSalesOrder()
            => NavigationManager.NavigateTo($"/SalesOrder/NULL/?CreateForDebtorID={Debtor!.DebtorID}&returnUrl={Uri.EscapeDataString(NavigationManager.Uri)}");

        public void NoAuthenticationToken()
            => NavigationManager.NavigateTo($"User/SignIn?returnUrl={Uri.EscapeDataString(NavigationManager.Uri)}");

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
