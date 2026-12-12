# Stage 1: .NET backend (cached independently from the frontend)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
WORKDIR /src

COPY api/Sindri.Core/Sindri.Core.csproj ./Sindri.Core/
COPY api/Sindri.Infrastructure/Sindri.Infrastructure.csproj ./Sindri.Infrastructure/
COPY api/Sindri.Application/Sindri.Application.csproj ./Sindri.Application/
COPY api/Sindri.Api/Sindri.Api.csproj ./Sindri.Api/
RUN dotnet restore Sindri.Api/Sindri.Api.csproj

COPY api/ ./
RUN dotnet publish Sindri.Api/Sindri.Api.csproj -c Release -o /app/publish --no-restore

# Stage 2: React + Tailwind frontend
FROM node:22-alpine AS web-build
WORKDIR /app/web

COPY web/package.json web/package-lock.json ./
RUN npm ci

COPY web/ ./
RUN npm run build

# Stage 3: Minimal production runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends openssh-client curl rclone \
    && rm -rf /var/lib/apt/lists/*

COPY --from=api-build /app/publish ./
COPY --from=web-build /app/web/dist ./wwwroot
COPY scripts/docker-entrypoint.sh /usr/local/bin/docker-entrypoint.sh
RUN groupadd --gid 10001 sindri \
    && useradd --uid 10001 --gid 10001 --home-dir /app --shell /usr/sbin/nologin --no-create-home sindri \
    && mkdir -p /app/data/keys \
    && chown -R sindri:sindri /app \
    && chmod 700 /app/data/keys \
    && chmod 755 /usr/local/bin/docker-entrypoint.sh

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    Storage__DataDirectory=/app/data

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["/usr/local/bin/docker-entrypoint.sh"]
CMD ["dotnet", "DevOpsTools.Api.dll"]
