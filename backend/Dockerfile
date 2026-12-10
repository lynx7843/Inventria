# Build the published app and a self-contained EF Core migration bundle in one
# SDK stage, then ship only the ASP.NET Core runtime - the SDK and dotnet-ef
# never need to exist in the image that actually runs in production.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src

COPY backend/inventria.csproj backend/
RUN dotnet restore backend/inventria.csproj

COPY backend/ backend/
RUN dotnet publish backend/inventria.csproj -c Release -o /app/publish --no-restore

# `ef migrations bundle` produces a standalone native executable that applies
# migrations without needing dotnet-ef or the SDK at container startup - see
# docker-entrypoint.sh. Building it re-executes Program.cs's top-level startup
# code to discover the DbContext, which throws before that if Jwt:Key looks
# unset - true during a build, which has no access to the real one from
# docker-compose's environment. This placeholder only ever exists in this
# build stage; docker-compose sets the real Jwt__Key on the final image's
# container at runtime, overriding it.
ENV Jwt__Key=docker-image-build-time-placeholder-never-used-at-runtime-32b
RUN dotnet tool install --global dotnet-ef --version 10.* \
    && ~/.dotnet/tools/dotnet-ef migrations bundle \
        --project backend/inventria.csproj \
        --configuration Release \
        --self-contained \
        --target-runtime linux-x64 \
        --output /app/publish/efbundle

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7 AS final
WORKDIR /app

# curl backs docker-compose.yml's healthcheck against GET /health - this
# image otherwise has neither curl nor wget.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .
COPY backend/docker-entrypoint.sh .
RUN chmod +x docker-entrypoint.sh efbundle
RUN mkdir -p logs wwwroot/uploads/avatars && chown -R $APP_UID logs wwwroot
USER $APP_UID

ENTRYPOINT ["./docker-entrypoint.sh"]
