# Azure setup

One-time steps that connect the repository to Azure. After that, every push to `main` deploys the API (Azure Container Apps) and the web app (Azure Static Web Apps) through `.github/workflows/deploy.yml`. Until the `AZURE_CLIENT_ID` repository variable exists, the deploy job is skipped.

All resources stay within free offers: Container Apps consumption grant, Azure SQL Database free offer (auto-pauses when the monthly allowance is used), Static Web Apps Free, Log Analytics with a 150 MB daily cap. Storage is free for 12 months on a free account, then costs cents per GB.

## Prerequisites

- An Azure subscription (free account, then pay-as-you-go so resources keep running — free limits still apply).
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) and [GitHub CLI](https://cli.github.com/), signed in (`az login`, `gh auth login`).

## 1. Resource group

```bash
az group create --name rg-jmac-prod --location polandcentral
```

If a service is not available in the region, use `westeurope`.

## 2. Microsoft Entra External ID (sign-in)

1. In the Entra admin center create an **external tenant** (free up to 50,000 monthly active users).
2. In that tenant register the **API** app: expose an API with the Application ID URI `api://jmac` and scopes `cv.readwrite`, `offers.readwrite`, `files.readwrite`, `ai.use`.
3. Register the **web** app as a single-page application with redirect URIs `http://localhost:5173/signin` and `<Static Web Apps URL>/signin` (known after the first deployment); grant it the API scopes.
   Add the **browser extension** as a single-page application redirect URI `https://<extension-id>.chromiumapp.org/`: `https://jcjjajnknigjogdgigefgijfmhfccgha.chromiumapp.org/` for development builds (the ID is fixed by the key in `apps/extension/wxt.config.ts`) and the Chrome Web Store ID after publishing.
   Register the **desktop** app as a public client (redirect URI `http://localhost`, mobile and desktop platform); see [Desktop app releases](desktop-release.md).
4. Add the Google and Microsoft identity providers and the e-mail one-time passcode sign-in method to a user flow.
5. Note the authority: `https://<tenant-subdomain>.ciamlogin.com/<tenant-id>/v2.0`.

## 3. Deployment identity for GitHub Actions (OIDC, no secrets)

In the tenant of the Azure subscription:

```bash
az ad app create --display-name jmac-github-deploy
az ad sp create --id <appId>
az ad app federated-credential create --id <appId> --parameters '{
  "name": "github-main",
  "issuer": "https://token.actions.githubusercontent.com",
  "subject": "repo:<owner>/JustMakeAwsomeCv:ref:refs/heads/main",
  "audiences": ["api://AzureADTokenExchange"]
}'
az role assignment create --assignee <appId> --role Contributor --scope /subscriptions/<subscription-id>/resourceGroups/rg-jmac-prod
az role assignment create --assignee <appId> --role "Role Based Access Control Administrator" --scope /subscriptions/<subscription-id>/resourceGroups/rg-jmac-prod
```

The second role is needed because the template grants the API identity access to Blob Storage.

## 4. Pull token for the private container image

Create a fine-grained or classic GitHub token with only `read:packages`. Container Apps uses it to pull the API image from GHCR when it scales from zero.

## 5. Gemini API key (optional)

The AI features use the Gemini API free tier. In [Google AI Studio](https://aistudio.google.com/) create a project **without billing** and an API key for it. Check the current free-tier limits of the models in `src/backend/Jmac.Api/appsettings.json` (`Ai:Extraction`) and the data-use terms for unpaid usage before turning the features on for other people. Without the key the API runs normally and the AI features answer `ai_not_configured`.

## 6. Repository variables and secrets

```bash
gh variable set AZURE_CLIENT_ID --body <appId>
gh variable set AZURE_TENANT_ID --body <tenant-id>
gh variable set AZURE_SUBSCRIPTION_ID --body <subscription-id>
gh variable set AZURE_RESOURCE_GROUP --body rg-jmac-prod
gh variable set AZURE_LOCATION --body polandcentral
gh variable set SQL_ADMIN_LOGIN --body <your user principal name>
gh variable set SQL_ADMIN_OBJECT_ID --body "$(az ad signed-in-user show --query id -o tsv)"
gh variable set AUTH_AUTHORITY --body "https://<tenant-subdomain>.ciamlogin.com/<tenant-id>/v2.0"
gh variable set AUTH_AUDIENCE --body api://jmac
gh variable set AUTH_WEB_CLIENT_ID --body <client ID of the web app registration>
gh variable set AUTH_WEB_SCOPES --body "api://jmac/cv.readwrite api://jmac/offers.readwrite api://jmac/files.readwrite"
gh variable set AUTH_DESKTOP_CLIENT_ID --body <client ID of the desktop app registration>   # desktop releases, see desktop-release.md
gh variable set BUDGET_CONTACT_EMAIL --body <e-mail for cost alerts>
gh variable set BUDGET_START_DATE --body 2026-12-01
gh secret set GHCR_PULL_TOKEN
gh secret set GEMINI_API_KEY   # optional, see step 5
gh secret set GEMINI_EVALUATION_API_KEY   # optional: the AI evaluation workflow, a free-tier key of a separate AI Studio project
```

## 7. First deployment

Run the **Deploy** workflow (Actions → Deploy → Run workflow) or push to `main`. Then grant the API identity access to the database once — connect to the `jmacdb` database as the SQL administrator (Azure portal query editor or `sqlcmd` with Entra authentication) and run `infra/sql/grant-api-identity.sql` with the `apiIdentityName` output (`id-jmac-prod-api`).

Check:

```bash
curl https://<api-fqdn>/health/live
```

The first request after a quiet period can take a few seconds (scale from zero); the first database query after an auto-pause can take up to a minute.

The workflow also deploys the PDF renderer (`ca-jmac-prod-pdf`): a container app without public ingress that only the API reaches, scaled to zero between uses. Its image (`jmac-pdf-renderer`, built from `src/backend/Jmac.PdfRenderer/Dockerfile`) holds the built web app and headless Chromium. The first PDF after a quiet period waits for it to start (up to about a minute).
