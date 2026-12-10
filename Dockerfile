# Container image for the customer portal (Linux, .NET 10). Build from this folder:
#   docker build -t jiwa-customer-portal .
# Settings come from environment variables at run time (see DEPLOY.md), eg JiwaAPIURL, JiwaAPIKey, Branding__CompanyName.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, so package downloads are cached until the project or package versions change
COPY Directory.Packages.props JiwaCustomerPortal.csproj ./
RUN dotnet restore JiwaCustomerPortal.csproj

COPY . .
# Restore again with all the source present: the SDK only adds the Blazor framework scripts package (blazor.web.js) once it
# sees the .razor components, so publishing with --no-restore would leave that script out.
RUN dotnet publish JiwaCustomerPortal.csproj -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .

# Run as the image's non-root user. The portal listens on port 5010 (Kestrel endpoint in appsettings.json).
USER $APP_UID
EXPOSE 5010
ENTRYPOINT ["dotnet", "JiwaCustomerPortal.dll"]
