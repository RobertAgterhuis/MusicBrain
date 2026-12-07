# Sonstellation worker image (D-50, ADR 0018): Sonstellation.Ingest in worker mode. Build context: repository root.
# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:df45bb838cf806ad4436aac1bf2246187824dd6b87c7c6d08b35238a33a57112 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY backend/ backend/
RUN dotnet publish backend/src/Sonstellation.Ingest/Sonstellation.Ingest.csproj -c Release -o /app -p:UseAppHost=false \
 && mkdir -p /data \
 && chown 1654:1654 /data

# Chiseled runtime (the ASP.NET one: the shared infrastructure references it): no shell, no package manager, non-root (NFR-05).
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled@sha256:d65614f569196c51b093c6ca79cd15c05ca048ab3b7308add972d04b225500c8 AS runtime
WORKDIR /app
COPY --from=build /app ./
# The data volume starts with this folder's owner, so the non-root user can write downloads to it.
COPY --from=build --chown=1654:1654 /data /data
ENV DOTNET_gcServer=0 \
    Worker__DataRoot=/data
USER $APP_UID
ENTRYPOINT ["dotnet", "Sonstellation.Ingest.dll", "worker"]
