FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, using only the files that decide which packages are needed
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/TransitPulse.Shared/TransitPulse.Shared.csproj src/TransitPulse.Shared/
COPY src/TransitPulse.Importer/TransitPulse.Importer.csproj src/TransitPulse.Importer/
RUN dotnet restore src/TransitPulse.Importer/TransitPulse.Importer.csproj

# Then the source code, and compile
COPY src/TransitPulse.Shared/ src/TransitPulse.Shared/
COPY src/TransitPulse.Importer/ src/TransitPulse.Importer/
RUN dotnet publish src/TransitPulse.Importer/TransitPulse.Importer.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

COPY --from=build /app .
COPY samples/gtfs-mini samples/gtfs-mini

USER $APP_UID
ENTRYPOINT ["dotnet", "TransitPulse.Importer.dll"]
