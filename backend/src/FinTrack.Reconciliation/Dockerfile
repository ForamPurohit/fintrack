FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/FinTrack.Contracts/FinTrack.Contracts.csproj src/FinTrack.Contracts/
COPY src/FinTrack.Infrastructure/FinTrack.Infrastructure.csproj src/FinTrack.Infrastructure/
COPY src/FinTrack.Reconciliation/FinTrack.Reconciliation.csproj src/FinTrack.Reconciliation/
RUN dotnet restore src/FinTrack.Reconciliation/FinTrack.Reconciliation.csproj
COPY src/ src/
RUN dotnet publish src/FinTrack.Reconciliation/FinTrack.Reconciliation.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
COPY --from=build /app .
USER app
ENTRYPOINT ["dotnet", "FinTrack.Reconciliation.dll"]
