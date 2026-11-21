# The PDF renderer: the .NET service, the built web app (render.html and its scripts, styles and fonts)
# and headless Chromium. Built from the repository root:
#   docker build -f src/backend/Jmac.PdfRenderer/Dockerfile -t jmac-pdf-renderer .

FROM node:26-bookworm-slim AS web
WORKDIR /repo
COPY . .
# The pnpm version the repository names in package.json ("packageManager").
RUN npm install --global "pnpm@$(node -p "require('./package.json').packageManager.split('@')[1]")" \
    && pnpm install --frozen-lockfile && pnpm turbo run build --filter @jmac/web

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY . .
RUN dotnet publish src/backend/Jmac.PdfRenderer --configuration Release --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
WORKDIR /app
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
COPY --from=build /app .
COPY --from=web /repo/apps/web/dist ./pages
# Playwright's driver (bundled Node.js) needs libatomic; then Chromium (headless shell) and the system
# libraries it needs, installed as root once.
RUN apt-get update \
    && apt-get install --yes --no-install-recommends libatomic1 \
    && dotnet Jmac.PdfRenderer.dll --install-browser \
    && rm -rf /var/lib/apt/lists/* \
    && chmod a+rx /app/.playwright/node/*/node \
    && chmod -R a+rX /ms-playwright
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Jmac.PdfRenderer.dll"]
