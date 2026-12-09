FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, using only the files that decide which packages are needed
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/TransitPulse.Shared/TransitPulse.Shared.csproj src/TransitPulse.Shared/
COPY src/TransitPulse.Worker/TransitPulse.Worker.csproj src/TransitPulse.Worker/
RUN dotnet restore src/TransitPulse.Worker/TransitPulse.Worker.csproj

# Then the source code, and compile
COPY src/TransitPulse.Shared/ src/TransitPulse.Shared/
COPY src/TransitPulse.Worker/ src/TransitPulse.Worker/
RUN dotnet publish src/TransitPulse.Worker/TransitPulse.Worker.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Create the replay-feed folder as root, then hand it to the app user,
# so a volume mounted here is writable by the Worker.
RUN mkdir -p /app/samples/feeds && chown $APP_UID /app/samples/feeds
USER $APP_UID
EXPOSE 8081
ENTRYPOINT ["dotnet", "TransitPulse.Worker.dll"]
