FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY ClientPortalApi.sln ./
COPY ClientPortal.Domain/*.csproj ClientPortal.Domain/
COPY ClientPortal.Core/*.csproj ClientPortal.Core/
COPY ClientPortal.Infrastructure/*.csproj ClientPortal.Infrastructure/
COPY ClientPortal.Api/*.csproj ClientPortal.Api/
COPY ClientPortal.Tests/*.csproj ClientPortal.Tests/
RUN dotnet restore ClientPortal.Api/ClientPortal.Api.csproj
COPY . .
RUN dotnet publish ClientPortal.Api/ClientPortal.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# Uploaded invoices, proofs and guard documents live here; mount a volume (or move to a cloud store) so they survive a redeploy.
RUN mkdir -p /data/files && chown -R $APP_UID /data
ENV Storage__Root=/data/files \
    ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ClientPortal.Api.dll"]
