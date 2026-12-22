# Development target with file watching for the local Compose environment.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS development
WORKDIR /src
RUN apt-get update && apt-get install -y --no-install-recommends fonts-dejavu-core && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /keys
ENV ASPNETCORE_ENVIRONMENT=Development \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_USE_POLLING_FILE_WATCHER=1 \
    DOTNET_WATCH_RESTART_ON_RUDE_EDIT=1 \
    DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
CMD ["dotnet", "watch", "--non-interactive", "run", "--project", "ControlOperativo.Web/ControlOperativo.Web.csproj", "--no-launch-profile", "--urls", "http://0.0.0.0:8080"]

# Build and publish the ASP.NET Core MVC application.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ARG APP_VERSION=local
COPY backend-dotnet/ ./
RUN dotnet restore ControlOperativo.sln
RUN dotnet publish ControlOperativo.Web/ControlOperativo.Web.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false \
    /p:InformationalVersion=${APP_VERSION}

# Small runtime image; the legacy Node/React application is not included.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ARG APP_VERSION=local
ENV APP_VERSION=${APP_VERSION}
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish ./
# Carpeta de llaves de Data Protection (volumen en producción) con dueño el usuario de la app.
RUN mkdir -p /keys && chown $APP_UID /keys
RUN apt-get update && apt-get install -y --no-install-recommends fonts-dejavu-core && rm -rf /var/lib/apt/lists/*
USER $APP_UID
ENTRYPOINT ["dotnet", "ControlOperativo.Web.dll"]
