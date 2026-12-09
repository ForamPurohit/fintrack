FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/FinTrack.Contracts/FinTrack.Contracts.csproj src/FinTrack.Contracts/
COPY src/FinTrack.Infrastructure/FinTrack.Infrastructure.csproj src/FinTrack.Infrastructure/
COPY src/FinTrack.Api/FinTrack.Api.csproj src/FinTrack.Api/
RUN dotnet restore src/FinTrack.Api/FinTrack.Api.csproj
COPY src/ src/
RUN dotnet publish src/FinTrack.Api/FinTrack.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "FinTrack.Api.dll"]
