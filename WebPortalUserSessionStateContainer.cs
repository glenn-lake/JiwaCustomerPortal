using JiwaFinancials.Jiwa.JiwaServiceModel;
using Microsoft.AspNetCore.Components.Authorization;

namespace JiwaCustomerPortal
{
    // Holds the signed-in portal user (Jiwa API session id, contact or staff details, debtor) for the current request or circuit.
    //
    // The session itself lives in the encrypted authentication cookie written at sign-in (see Services/PortalAuthentication.cs),
    // so it survives page reloads and new tabs and is available to statically rendered pages. This container reads it from the
    // current AuthenticationState; inject it with:
    //   @inject WebPortalUserSessionStateContainer WebPortalUserSessionStateContainer
    public class WebPortalUserSessionStateContainer
    {
        private readonly Services.StaffLoginAccess staffLoginAccess;
        private readonly ILogger<WebPortalUserSessionStateContainer> logger;
        private readonly AuthenticationStateProvider authenticationStateProvider;
        private WebPortalUserSession? session;

        public WebPortalUserSessionStateContainer(Services.StaffLoginAccess staffLoginAccess, ILogger<WebPortalUserSessionStateContainer> logger, AuthenticationStateProvider authenticationStateProvider)
        {
            this.staffLoginAccess = staffLoginAccess;
            this.logger = logger;
            this.authenticationStateProvider = authenticationStateProvider;
        }

        public event Action? OnChange;

        public bool IsLoaded { get; private set; }

        public WebPortalUserSession? WebPortalUserSession
        {
            get
            {
                if (!IsLoaded)
                {
                    // The server's authentication state is already known when a component renders, so this completes synchronously.
                    Task<AuthenticationState> stateTask = authenticationStateProvider.GetAuthenticationStateAsync();
                    if (stateTask.IsCompletedSuccessfully)
                    {
                        Load(stateTask.Result);
                    }
                }

                return IsSessionAllowed(session) ? session : null;
            }
        }

        public async Task LoadAsync()
        {
            if (!IsLoaded)
            {
                Load(await authenticationStateProvider.GetAuthenticationStateAsync());
            }
        }

        public bool IsStaff => WebPortalUserSession?.AuthProvider == "credentials";

        // For staff viewing the portal as a customer (see /account/view-as): the chosen debtor.
        public string? ViewingDebtorID => IsStaff ? viewingDebtorID : null;
        public string? ViewingDebtorName => IsStaff ? viewingDebtorName : null;

        // The debtor whose account, orders, quotes and billing pages show: the customer's own, or the one staff are viewing as.
        public string? EffectiveDebtorID => IsStaff ? ViewingDebtorID : WebPortalUserSession?.DebtorID;

        private string? viewingDebtorID;
        private string? viewingDebtorName;

        private void Load(AuthenticationState state)
        {
            session = Services.PortalAuthentication.GetSession(state.User);
            (viewingDebtorID, viewingDebtorName) = Services.PortalAuthentication.GetViewingDebtor(state.User);
            IsLoaded = true;
        }

        private bool IsSessionAllowed(WebPortalUserSession? value)
        {
            if (value?.AuthProvider == "credentials" && !staffLoginAccess.IsAllowed)
            {
                logger.LogWarning("Staff session denied for remote IP {RemoteIpAddress}.", staffLoginAccess.RemoteIpAddress);
                return false;
            }

            return true;
        }

        // Pages call this with null when the Jiwa API rejects the session, so the rest of this page or circuit treats the user as signed out.
        // The cookie itself is cleared by the next request's revalidation or by signing in again.
        public void SetWebPortalUserSession(WebPortalUserSession? value)
        {
            session = value;
            IsLoaded = true;
            NotifyStateChanged();
        }

        private void NotifyStateChanged() => OnChange?.Invoke();
    }
}
