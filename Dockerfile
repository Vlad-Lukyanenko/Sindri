# Stage 1: Build React + Tailwind frontend
FROM node:22-alpine AS frontend
WORKDIR /src/web

COPY web/package.json web/package-lock.json ./
RUN npm ci

COPY web/ ./
RUN npm run build

# Stage 2: Build and publish .NET 10 ASP.NET Core backend with bundled frontend assets
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src

COPY api/Sindri.sln ./
COPY api/Sindri.Core/Sindri.Core.csproj ./Sindri.Core/
COPY api/Sindri.Infrastructure/Sindri.Infrastructure.csproj ./Sindri.Infrastructure/
COPY api/Sindri.Application/Sindri.Application.csproj ./Sindri.Application/
COPY api/Sindri.Api/Sindri.Api.csproj ./Sindri.Api/
RUN dotnet restore Sindri.sln

COPY api/ ./
COPY --from=frontend /src/web/dist ./Sindri.Api/wwwroot
RUN dotnet publish Sindri.Api/Sindri.Api.csproj -c Release -o /app/publish --no-restore

# Stage 3: Minimal production runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends openssh-client curl rclone \
    && rm -rf /var/lib/apt/lists/*

COPY --from=backend /app/publish ./
RUN mkdir -p /app/data

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    Storage__DataDirectory=/app/data \
    SINDRI_DB_PATH=/app/data/sindri.db

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "DevOpsTools.Api.dll"]