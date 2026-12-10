# Deploying to Azure Container Apps

This runs the portal as a container on Azure Container Apps, which suits demos and pilots on its free monthly allowance (per
subscription: 180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests). At 0.25 vCPU and 0.5 GiB that is about
200 hours a month of the portal actually running. With scale to zero it only runs while someone has it open, so the first
visit after a quiet spell takes a few seconds while it starts.

> **Fixed outbound IP:** if the Jiwa API only accepts known IP addresses, note that a Consumption-only Container Apps
> environment (the free setup below) has outbound addresses that can change. A fixed address needs a workload profiles
> environment in your own virtual network with a NAT gateway and static public IP, which is charged by the hour. The
> same image also runs on Azure App Service (Linux, Basic tier or above), whose small set of outbound addresses only
> changes if the app is recreated or moves tier.

What you need:

- An Azure subscription and the Azure CLI (`az`) with the Container Apps extension.
- The Jiwa API reachable from the internet over HTTPS (the portal calls it from Azure, not from your network).
- The container image, built by the **Container image** GitHub workflow on every push to `master` and published to
  `ghcr.io/glenn-lake/jiwacustomerportal`.

## 1. The image

The workflow in `.github/workflows/container-image.yml` publishes three tags: `latest` (master), `sha-<commit>`
(every build) and `v1.2.3` for version tags. Deploy a `sha-` or version tag, not `latest`, so each update is a
clear new revision you can roll back.

GitHub packages start private. Either make the package public (Package settings → Change visibility; the image holds
no secrets, settings come from environment variables) or give Azure a GitHub token with `read:packages` (step 5).

To build and run it locally instead:

```powershell
docker build -t jiwa-customer-portal .
```

```powershell
docker run --rm -p 5010:5010 -e JiwaAPIURL=https://your-jiwa-api:7778 -e JiwaAPIKey=<key> jiwa-customer-portal
```

## 2. Settings

Everything in `appsettings.json` can be set with an environment variable; nested names use `__`
(eg `Branding__CompanyName`) and list items an index (eg `StaffLoginAllowedCidrs__0`).

| Setting | Value | Secret? |
|---|---|---|
| `JiwaAPIURL` | eg `https://jiwa.example.com:7778` | |
| `JiwaAPIKey` | the portal's Jiwa API key | yes |
| `DataProtection__KeysBlobUri` | blob URL with a SAS token (step 3) | yes |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true`: Container Apps handles HTTPS and forwards plain HTTP; this lets the app see the real scheme (secure cookies) and client IP (staff IP rules). Only set it behind a proxy like this. | |
| `ShowDiagnostics` | `false` | |
| `AllowCustomerLogin`, `AllowStaffLogin` | `true` / `false` | |
| `StaffLoginAllowedCidrs__0`, `__1`, … | IP ranges staff may sign in from. The default allows everywhere. | |
| `IntegrationTicket__RedemptionSecret` | only when another app redeems integration tickets | yes |
| `Branding__CompanyName`, `Branding__LogoUrl`, `Branding__BrandColour`, `Branding__WelcomeText`, `Branding__SupportEmail`, `Branding__SupportPhone` | see README "Branding" | |
| `StartupApiAttempts`, `StartupApiRetrySeconds` | tries to reach the Jiwa API at startup (default 6, 10 s apart) before the portal gives up | |

The portal listens on port **5010** (set in `appsettings.json`).

**Sign-in keys:** the sign-in cookie and tickets are encrypted with keys that must survive restarts, or every restart
(including scale to zero) signs everyone out. Keep them in a storage account (`DataProtection__KeysBlobUri`, below)
or a folder on persistent storage (`DataProtection__KeysFolder`).

## 3. Create the Azure resources (PowerShell)

Pick your own names; storage account names are lower-case letters and digits, unique across Azure.

```powershell
$rg = "rg-customer-portal"; $location = "australiaeast"; $env = "cae-customer-portal"; $app = "customer-portal"; $storage = "custportalkeys001"
```

```powershell
az login
```

```powershell
az extension add --name containerapp --upgrade
```

```powershell
az provider register --namespace Microsoft.App
```

```powershell
az group create --name $rg --location $location
```

Storage for the sign-in keys (costs cents a month):

```powershell
az storage account create --name $storage --resource-group $rg --location $location --sku Standard_LRS --kind StorageV2 --min-tls-version TLS1_2 --allow-blob-public-access false
```

```powershell
az storage container create --account-name $storage --name dataprotection --auth-mode key
```

```powershell
$keysBlobUri = az storage blob generate-sas --account-name $storage --container-name dataprotection --name keys.xml --permissions racw --expiry 2028-12-31 --https-only --full-uri --output tsv
```

The SAS token expires on the date given; renew it (and update the secret) before then.

The Container Apps environment, without Log Analytics (which charges for collected logs):

```powershell
az containerapp env create --name $env --resource-group $rg --location $location --logs-destination none
```

## 4. Create the app

One replica at most: each signed-in browser's session lives in that replica's memory. Zero replicas when idle.

```powershell
az containerapp create --name $app --resource-group $rg --environment $env `
  --image ghcr.io/glenn-lake/jiwacustomerportal:sha-<commit> `
  --target-port 5010 --ingress external `
  --cpu 0.25 --memory 0.5Gi --min-replicas 0 --max-replicas 1 `
  --secrets "jiwa-api-key=<your Jiwa API key>" "keys-blob-uri=$keysBlobUri" `
  --env-vars "JiwaAPIURL=https://your-jiwa-api:7778" "JiwaAPIKey=secretref:jiwa-api-key" "DataProtection__KeysBlobUri=secretref:keys-blob-uri" "ASPNETCORE_FORWARDEDHEADERS_ENABLED=true" "ShowDiagnostics=false" "Branding__CompanyName=Customer Portal"
```

If the image is private, add `--registry-server ghcr.io --registry-username <github user> --registry-password <token with read:packages>`.

The portal's address:

```powershell
az containerapp show --name $app --resource-group $rg --query properties.configuration.ingress.fqdn --output tsv
```

## 5. Updating

After the workflow builds a new image, point the app at its tag:

```powershell
az containerapp update --name $app --resource-group $rg --image ghcr.io/glenn-lake/jiwacustomerportal:sha-<commit>
```

Change a setting with `az containerapp update --set-env-vars "Name=value"`, or a secret with `az containerapp secret set`.
To see why it isn't starting (eg it can't reach the Jiwa API):

```powershell
az containerapp logs show --name $app --resource-group $rg --type console --tail 100
```

## 6. Your own domain (optional)

Add a CNAME from eg `portal.example.com` to the app's address, plus the `asuid` TXT record that this command asks for,
then bind it with a free managed certificate:

```powershell
az containerapp hostname add --name $app --resource-group $rg --hostname portal.example.com
```

```powershell
az containerapp hostname bind --name $app --resource-group $rg --environment $env --hostname portal.example.com --validation-method CNAME
```

## Checks before inviting customers

- The Jiwa API is up whenever the portal may start. The portal retries for about a minute, then stops; Azure restarts it.
- `ShowDiagnostics` is `false`, and `StaffLoginAllowedCidrs` limits staff sign-in if you want it to.
- Sign in, restart the app (`az containerapp revision restart --name $app --resource-group $rg --revision <name from az containerapp revision list>`), and check you're still signed in (proves the keys persist).
