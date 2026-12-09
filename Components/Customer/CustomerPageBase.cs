using JiwaFinancials.Jiwa.JiwaServiceModel;
using JiwaFinancials.Jiwa.JiwaServiceModel.Debtors;
using Microsoft.AspNetCore.Components;
using ServiceStack;

namespace JiwaCustomerPortal.Components.Customer;

// Base for the pages that show one customer's account: Orders, Quotes, Billing and Account.
// A signed-in customer sees their own debtor. Staff see the customer they chose with "View as customer" on the Customers page;
// until they choose one, NeedsCustomer is true and the page asks them to.
public abstract class CustomerPageBase : ComponentBase
{
    [Inject] protected NavigationManager NavigationManager { get; set; } = default!;
    [Inject] protected WebPortalUserSessionStateContainer WebPortalUserSessionStateContainer { get; set; } = default!;
    [Inject] protected BrowserService BrowserService { get; set; } = default!;
    [Inject] protected ILogger<CustomerPageBase> Logger { get; set; } = default!;

    // A counter rather than a flag, because requests overlap.
    private int apiRequestInProgressCount;
    protected bool APIRequestInProgress => apiRequestInProgressCount > 0;
    protected string? statusMessage;
    protected Microsoft.FluentUI.AspNetCore.Components.MessageBarIntent? statusIntent;

    // Shows an exception: the Jiwa API's own message for API errors, otherwise a generic sentence (the exception is logged).
    protected void ShowError(Exception ex)
    {
        if (ex is WebServiceException webServiceException)
        {
            statusMessage = webServiceException.ErrorMessage;
        }
        else
        {
            Logger.LogError(ex, "Unexpected error on {Page}", GetType().Name);
            statusMessage = StatusMessage.GenericError;
        }
        statusIntent = null;
    }

    protected void ShowSuccess(string message)
    {
        statusMessage = message;
        statusIntent = Microsoft.FluentUI.AspNetCore.Components.MessageBarIntent.Success;
    }

    protected Debtor? Debtor { get; set; }
    protected bool NeedsCustomer { get; private set; }
    protected bool IsStaff => WebPortalUserSessionStateContainer.IsStaff;
    protected bool IsViewingAsCustomer => IsStaff && Debtor != null;

    // Customer admins manage their own contacts; staff can manage any customer's.
    protected bool CanManageContacts => IsStaff || WebPortalUserSessionStateContainer.WebPortalUserSession?.IsAdminRole == true;

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();

        try
        {
            await WebPortalUserSessionStateContainer.LoadAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
            return;
        }

        if (WebPortalUserSessionStateContainer.WebPortalUserSession == null)
        {
            NavigateToSignIn();
            return;
        }

        if (IsStaff)
        {
            string? debtorID = WebPortalUserSessionStateContainer.ViewingDebtorID;
            if (string.IsNullOrEmpty(debtorID))
            {
                NeedsCustomer = true;
                return;
            }

            Debtor = await SendToAPI(new DebtorGETRequest { DebtorID = debtorID });
        }
        else
        {
            Debtor = await SendToAPI(new CustomerDebtorGETRequest());
        }

        if (Debtor != null)
        {
            await OnDebtorLoadedAsync();
        }
    }

    // Called once the debtor has been read; set up queries and grids here.
    protected virtual Task OnDebtorLoadedAsync() => Task.CompletedTask;

    protected void NavigateToSignIn()
        => NavigationManager.NavigateTo($"User/SignIn?returnUrl={Uri.EscapeDataString(NavigationManager.Uri)}");

    public void NoAuthenticationToken() => NavigateToSignIn();

    public void APIException(Exception ex)
    {
        if (ex is WebServiceException { StatusCode: 401 })
        {
            WebPortalUserSessionStateContainer.SetWebPortalUserSession(null);
            NavigateToSignIn();
        }
        else
        {
            ShowError(ex);
        }
    }

    protected async Task<TResponse?> SendToAPI<TResponse>(IReturn<TResponse> requestDTO)
    {
        apiRequestInProgressCount++;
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
            apiRequestInProgressCount--;
        }

        return default;
    }

    // For AutoQuery list routes, which are GET only.
    protected async Task<TResponse?> QueryAPI<TResponse>(IReturn<TResponse> requestDTO)
    {
        apiRequestInProgressCount++;
        try
        {
            return await JiwaAPI.GetAsync(requestDTO, WebPortalUserSessionStateContainer.WebPortalUserSession?.Id, null);
        }
        catch (Exception ex)
        {
            APIException(ex);
        }
        finally
        {
            apiRequestInProgressCount--;
        }

        return default;
    }

    protected async Task DeleteFromAPI(IReturnVoid requestDTO)
    {
        apiRequestInProgressCount++;
        try
        {
            await JiwaAPI.DeleteAsync<IReturnVoid>(requestDTO, WebPortalUserSessionStateContainer.WebPortalUserSession?.Id, null);
        }
        catch (Exception ex)
        {
            APIException(ex);
        }
        finally
        {
            apiRequestInProgressCount--;
        }
    }
}
