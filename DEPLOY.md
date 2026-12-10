# Deploying to Azure Container Apps

This runs the portal as a container on Azure Container Apps, which suits demos and pilots on its free monthly allowance (per
subscription: 180,000 vCPU-seconds, 360,000 GiB-seconds and 2 million requests). At 0.25 vCPU and 0.5 GiB that is about
200 hours a month of the portal actually running. With scale to zero it only runs while someone has it open, so the first
visit after a quiet spell takes a few seconds while it starts.

The portal goes into the **existing** Container Apps environment in `rg-commando-uat`. That environment is in a virtual
network with a NAT gateway, so the portal calls the Jiwa API from the NAT gateway's fixed public IP. That IP is what the
API allow-lists. The steps below only read the environment and add a new app to it. They don't change the environment,
its network or anything else in `rg-commando-uat`. The portal's own resources (the app and a small storage account for
sign-in keys) go in a separate resource group, so removing the portal later is one command.

Running costs: the environment, NAT gateway and IPs are already paid for. The portal adds only its own running time
(free within the allowance above), a few cents of NAT data and key storage, and log ingestion if the environment sends
logs to Log Analytics.

What you need:

- An Azure subscription and the Azure CLI (`az`) with the Container Apps extension, signed in with rights to create
  apps in the environment (eg Contributor on the new resource group plus
  `Microsoft.App/managedEnvironments/join/action` on the environment).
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

## 3. Look up the existing environment (read-only, PowerShell)

```powershell
az login
```

```powershell
az extension add --name containerapp --upgrade
```

```powershell
$envRg = "rg-commando-uat"
```

```powershell
az containerapp env list --resource-group $envRg --query "[].name" --output tsv
```

Put the environment's name from that list into `$env`, then read its ID, region and settings:

```powershell
$env = "<environment name>"
```

```powershell
$envId = az containerapp env show --name $env --resource-group $envRg --query id --output tsv
```

```powershell
$location = az containerapp env show --name $env --resource-group $envRg --query location --output tsv
```

```powershell
az containerapp env show --name $env --resource-group $envRg --query "{internal:properties.vnetConfiguration.internal, subnet:properties.vnetConfiguration.infrastructureSubnetId, profiles:properties.workloadProfiles[].{name:name,type:workloadProfileType}, logs:properties.appLogsConfiguration.destination, inboundIp:properties.staticIp, domain:properties.defaultDomain}"
```

What to look for:

- **internal**: `false` or empty means apps can have a public address, which customers need. If it's `true`, the
  environment is only reachable inside the virtual network, and the portal needs something public in front of it
  (Application Gateway or Front Door). That's outside this guide.
- **profiles**: there should be one of type `Consumption`. The portal runs there (pay per use, scales to zero) and
  doesn't need a dedicated profile.
- **logs**: `log-analytics` means the portal's console output is collected there and charged per GB. The portal logs
  little.

The IP the Jiwa API must allow is the NAT gateway's public IP on the environment's subnet:

```powershell
$subnet = az containerapp env show --name $env --resource-group $envRg --query properties.vnetConfiguration.infrastructureSubnetId --output tsv
```

```powershell
$nat = az network vnet subnet show --ids $subnet --query natGateway.id --output tsv
```

```powershell
az network nat gateway show --ids $nat --query "publicIpAddresses[].id" --output tsv | ForEach-Object { az network public-ip show --ids $_ --query ipAddress --output tsv }
```

If the environment's other apps already call the Jiwa API, that IP is already allowed.

## 4. Create the portal's resources (PowerShell)

Pick your own names. Storage account names are lower-case letters and digits and must be unique across Azure. The new
resource group must be in the same subscription; it doesn't have to be in the same region, but the storage account
should be.

```powershell
$rg = "rg-customer-portal"; $app = "customer-portal"; $storage = "custportalkeys001"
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

## 5. Create the app

The app joins the existing environment by its ID. It runs on the `Consumption` profile with at most one replica,
because each signed-in browser's session lives in that replica's memory, and zero replicas when idle.

```powershell
az containerapp create --name $app --resource-group $rg --environment $envId --workload-profile-name Consumption `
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

## 6. Updating

After the workflow builds a new image, point the app at its tag:

```powershell
az containerapp update --name $app --resource-group $rg --image ghcr.io/glenn-lake/jiwacustomerportal:sha-<commit>
```

Change a setting with `az containerapp update --set-env-vars "Name=value"`, or a secret with `az containerapp secret set`.
To see why it isn't starting (eg it can't reach the Jiwa API):

```powershell
az containerapp logs show --name $app --resource-group $rg --type console --tail 100
```

## 7. Your own domain (optional)

Add a CNAME from eg `portal.example.com` to the app's address, plus the `asuid` TXT record that this command asks for,
then bind it with a free managed certificate:

```powershell
az containerapp hostname add --name $app --resource-group $rg --hostname portal.example.com
```

```powershell
az containerapp hostname bind --name $app --resource-group $rg --environment $envId --hostname portal.example.com --validation-method CNAME
```

## Checks before inviting customers

- The Jiwa API allows the NAT gateway's IP (step 3). If it doesn't, the log shows the portal failing to reach the API
  at startup.
- The Jiwa API is up whenever the portal may start. The portal retries for about a minute, then stops; Azure restarts it.
- `ShowDiagnostics` is `false`, and `StaffLoginAllowedCidrs` limits staff sign-in if you want it to.
- Sign in, restart the app (`az containerapp revision restart --name $app --resource-group $rg --revision <name from az containerapp revision list>`), and check you're still signed in (proves the keys persist).

## Removing the portal

This deletes the app and its key storage. The shared environment in `rg-commando-uat` is not touched.

```powershell
az group delete --name $rg
```
