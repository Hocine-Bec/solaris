# The demo tool's image (docs/operations.md, Demo data), built from the repository root:
#   docker build -f backend/tools/Solaris.Demo/Dockerfile -t solaris-demo .
# The same base images as the API's (backend/Dockerfile). Its folder /demo holds the device keys, in a volume.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json ./
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/Domain/Domain.csproj backend/src/Domain/
COPY backend/src/Application/Application.csproj backend/src/Application/
COPY backend/src/Infrastructure/Infrastructure.csproj backend/src/Infrastructure/
COPY backend/tools/Solaris.Simulation/Solaris.Simulation.csproj backend/tools/Solaris.Simulation/
COPY backend/tools/Solaris.Demo/Solaris.Demo.csproj backend/tools/Solaris.Demo/
RUN dotnet restore backend/tools/Solaris.Demo/Solaris.Demo.csproj
COPY backend/src/Domain/ backend/src/Domain/
COPY backend/src/Application/ backend/src/Application/
COPY backend/src/Infrastructure/ backend/src/Infrastructure/
COPY backend/tools/Solaris.Simulation/ backend/tools/Solaris.Simulation/
COPY backend/tools/Solaris.Demo/ backend/tools/Solaris.Demo/
RUN dotnet publish backend/tools/Solaris.Demo/Solaris.Demo.csproj -c Release --no-restore -o /app && mkdir /demo

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS final
WORKDIR /app
COPY --from=build /app ./
# Owned by the app user, so a new volume mounted there takes that owner and the tool can write the keys
COPY --from=build --chown=$APP_UID:$APP_UID /demo /demo
USER $APP_UID
ENV Demo__DevicesPath=/demo/devices.csv
ENTRYPOINT ["dotnet", "Solaris.Demo.dll"]
CMD ["seed"]
