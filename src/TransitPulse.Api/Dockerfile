FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, using only the files that decide which packages are needed
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/TransitPulse.Shared/TransitPulse.Shared.csproj src/TransitPulse.Shared/
COPY src/TransitPulse.Api/TransitPulse.Api.csproj src/TransitPulse.Api/
RUN dotnet restore src/TransitPulse.Api/TransitPulse.Api.csproj

# Then the source code, and compile
COPY src/TransitPulse.Shared/ src/TransitPulse.Shared/
COPY src/TransitPulse.Api/ src/TransitPulse.Api/
RUN dotnet publish src/TransitPulse.Api/TransitPulse.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TransitPulse.Api.dll"]

