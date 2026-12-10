using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace JiwaCustomerPortal
{
    // Marks a page or component as interactive (it runs over a live server connection).
    //
    // Use @attribute [type: RenderModeInteractiveServer] rather than @rendermode InteractiveServer: a component cannot combine
    // @rendermode with generic type parameters, which JiwaAPIAutoQueryGrid needs. https://github.com/dotnet/razor/issues/9683
    //
    // Prerendering is off: these pages call the Jiwa API when they initialise, and prerendering would make every call twice.
    // The surrounding layout still renders on the server immediately, and the page shows its own loading state.
    public class RenderModeInteractiveServer : RenderModeAttribute
    {
        public override IComponentRenderMode Mode => new InteractiveServerRenderMode(prerender: false);
    }
}
