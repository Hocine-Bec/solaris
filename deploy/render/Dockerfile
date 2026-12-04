# The one-container image for Render's free web service (docs/operations.md, Deployment on Render), built from the
# repository root:
#   docker build -f deploy/render/Dockerfile -t solaris-render .
# The API serves the staff app's files itself (StaffApp:Root), and the readings simulator runs beside it (start.sh):
# the free plan gives one service, with no Caddy and no second container. It listens on 8080 over plain HTTP; TLS ends
# at Render's edge.

# The staff app, built for /crm/ (its base path), with the brand it shares with the marketing site
FROM node:26-alpine AS staff
WORKDIR /repo/frontend
COPY frontend/staff/package.json frontend/staff/package-lock.json staff/
RUN cd staff && npm ci
COPY frontend/brand/ brand/
COPY frontend/staff/ staff/
RUN cd staff && npm run build

# The API and the demo tool, restored before the sources are copied, so the packages stay cached
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json ./
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/Domain/Domain.csproj backend/src/Domain/
COPY backend/src/Application/Application.csproj backend/src/Application/
COPY backend/src/Infrastructure/Infrastructure.csproj backend/src/Infrastructure/
COPY backend/src/WebAPI/WebAPI.csproj backend/src/WebAPI/
COPY backend/tools/Solaris.Simulation/Solaris.Simulation.csproj backend/tools/Solaris.Simulation/
COPY backend/tools/Solaris.Demo/Solaris.Demo.csproj backend/tools/Solaris.Demo/
RUN dotnet restore backend/src/WebAPI/WebAPI.csproj && dotnet restore backend/tools/Solaris.Demo/Solaris.Demo.csproj
COPY backend/src/ backend/src/
COPY backend/tools/Solaris.Simulation/ backend/tools/Solaris.Simulation/
COPY backend/tools/Solaris.Demo/ backend/tools/Solaris.Demo/
RUN dotnet publish backend/src/WebAPI/WebAPI.csproj -c Release --no-restore -o /out/api \
 && dotnet publish backend/tools/Solaris.Demo/Solaris.Demo.csproj -c Release --no-restore -o /out/demo

# Run: Ubuntu with a shell (unlike the API's chiseled image), for start.sh's two processes; as the non-root user. It
# carries the time-zone data the local days need (BR-P4) and ICU.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS final
WORKDIR /app
COPY --from=build /out/api api/
COPY --from=build /out/demo demo/
COPY --from=staff /repo/frontend/staff/dist crm/
COPY deploy/render/start.sh ./
USER $APP_UID
# Two .NET processes in a small instance: the workstation collector keeps each one's memory low
ENV DOTNET_gcServer=0 \
    StaffApp__Root=/app/crm \
    Demo__ApiUrl=http://localhost:8080 \
    Demo__DevicesPath=/etc/secrets/demo-devices.csv \
    Demo__StatePath=/tmp/demo-devices.csv.sent
EXPOSE 8080
ENTRYPOINT ["/bin/sh", "/app/start.sh"]
