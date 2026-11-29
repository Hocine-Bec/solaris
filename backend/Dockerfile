# The API's image (docs/operations.md, Build and CI), built from the repository root:
#   docker build -f backend/Dockerfile -t solaris-api .
# It listens on 8080 over plain HTTP; TLS ends at the platform's edge. Settings come from environment variables.

# Build: the SDK, restoring before the sources are copied, so the packages stay cached while only code changes
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json ./
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/Domain/Domain.csproj backend/src/Domain/
COPY backend/src/Application/Application.csproj backend/src/Application/
COPY backend/src/Infrastructure/Infrastructure.csproj backend/src/Infrastructure/
COPY backend/src/WebAPI/WebAPI.csproj backend/src/WebAPI/
RUN dotnet restore backend/src/WebAPI/WebAPI.csproj
COPY backend/src/ backend/src/
RUN dotnet publish backend/src/WebAPI/WebAPI.csproj -c Release --no-restore -o /app

# Run: Ubuntu chiseled, with no shell or package manager, as a non-root user. "extra" adds the time-zone data the
# local days need (BR-P4) and ICU.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS final
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "WebAPI.dll"]
