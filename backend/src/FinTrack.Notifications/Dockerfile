FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/FinTrack.Contracts/FinTrack.Contracts.csproj src/FinTrack.Contracts/
COPY src/FinTrack.Infrastructure/FinTrack.Infrastructure.csproj src/FinTrack.Infrastructure/
COPY src/FinTrack.Notifications/FinTrack.Notifications.csproj src/FinTrack.Notifications/
RUN dotnet restore src/FinTrack.Notifications/FinTrack.Notifications.csproj
COPY src/ src/
RUN dotnet publish src/FinTrack.Notifications/FinTrack.Notifications.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
COPY --from=build /app .
USER app
ENTRYPOINT ["dotnet", "FinTrack.Notifications.dll"]
