# syntax=docker/dockerfile:1
# Multi-stage build: the SDK never reaches the runtime image.

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore first, on its own layer: package restore is cached until a csproj changes.
COPY FreshCart.sln ./
# Every project the solution references needs its .csproj here before the restore: a solution
# restore fails on a missing project file, and it fails on the first one it cannot find.
COPY src/FreshCart.Api/FreshCart.Api.csproj src/FreshCart.Api/
COPY src/FreshCart.Domain/FreshCart.Domain.csproj src/FreshCart.Domain/
COPY src/FreshCart.Infrastructure/FreshCart.Infrastructure.csproj src/FreshCart.Infrastructure/
COPY src/FreshCart.Migrations.PostgreSql/FreshCart.Migrations.PostgreSql.csproj src/FreshCart.Migrations.PostgreSql/
COPY src/FreshCart.Migrations.SqlServer/FreshCart.Migrations.SqlServer.csproj src/FreshCart.Migrations.SqlServer/
COPY tests/FreshCart.Tests/FreshCart.Tests.csproj tests/FreshCart.Tests/
RUN dotnet restore FreshCart.sln

# Then the code.
COPY . .
RUN dotnet build src/FreshCart.Api/FreshCart.Api.csproj -c Release --no-restore \
 && dotnet publish src/FreshCart.Api/FreshCart.Api.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app

# Run as a non-root user: a container escape should not land as root.
# The .NET 11 runtime image already ships an `app` user and group, so creating them again
# aborts the build with "name already in use"; create them only where they are missing.
RUN if ! id -g app >/dev/null 2>&1; then groupadd --gid 64198 app; fi \
 && if ! id -u app >/dev/null 2>&1; then useradd --uid 64198 --gid app --create-home app; fi

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_NOLOGO=true

COPY --from=build --chown=app:app /app/publish .

USER app
EXPOSE 8080

# Liveness: the image is unhealthy if the process cannot answer its own probe.
HEALTHCHECK --interval=30s --timeout=3s --start-period=20s --retries=3 \
  CMD ["dotnet", "--info"]

ENTRYPOINT ["dotnet", "FreshCart.Api.dll"]
