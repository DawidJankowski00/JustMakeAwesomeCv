# Load tests (k6)

A light load test of the API: signed-in users reading their pipeline (list, offer, timeline, funnel), searching,
syncing from the start and adding offers. It is not part of CI; run it before a release and after changes to queries,
indexes or the sync feed.

`api.js` signs in through the development token endpoint, so it runs only against an API in the `Development`
environment, never against Azure. Each virtual user gets its own account (`load-N@example.test`) with 50 offers the
first time it runs.

## Run

Use a throwaway database, so the test accounts never land in your development data:

```powershell
docker run -d --name jmac-load-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=<a password> -p 14330:1433 mcr.microsoft.com/mssql/server:2025-latest
docker run -d --name jmac-load-blobs -p 10010:10000 mcr.microsoft.com/azure-storage/azurite azurite-blob --blobHost 0.0.0.0
```

Start the API against them in Release (the Development environment applies migrations on start; the Azurite key is
the well-known one from the Azurite documentation):

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__jmacdb = 'Server=localhost,14330;Database=jmacload;User Id=sa;Password=<a password>;TrustServerCertificate=true'
$env:ConnectionStrings__blobs = 'DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=<the Azurite key>;BlobEndpoint=http://127.0.0.1:10010/devstoreaccount1'
dotnet run -c Release --project src/backend/Jmac.Api --urls http://localhost:5080
```

Run k6 (installed, or in Docker):

```powershell
Get-Content tests/load/api.js -Raw | docker run --rm -i -e API_URL=http://host.docker.internal:5080 grafana/k6:1.3.0 run -
```

Options (environment variables): `API_URL` (default `http://localhost:5080`), `USERS` (virtual users, default 20),
`DURATION` (the steady part, default `2m`), `SEED_OFFERS` (offers per new account, default 50).

Remove the containers afterwards: `docker rm -f jmac-load-sql jmac-load-blobs`.

## Thresholds

The run fails when more than 1% of requests fail, or the 95th percentile is above 300 ms for reads or 500 ms for
writes and sync pages. The virtual users do not pause between requests, so 20 of them load the API far more than 20
people would. These are targets for one API replica on a developer machine; the Azure numbers depend on the
database tier.

## Results

| Date       | Machine                       | Users | Requests/s | p95 read | p95 write | p95 sync | Failed |
| ---------- | ----------------------------- | ----- | ---------- | -------- | --------- | -------- | ------ |
| 2026-11-23 | Windows 11, 28 GB, Docker SQL | 20    | 470        | 33 ms    | 102 ms    | 112 ms   | 0%     |
