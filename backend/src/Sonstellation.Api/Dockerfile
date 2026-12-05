# Sonstellation API image (ADR 0013). Build context: repository root.
# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY backend/ backend/
# The build regenerates contracts/openapi.json; inside the image that copy is discarded (CI checks drift on the host).
RUN mkdir -p contracts \
 && dotnet publish backend/src/Sonstellation.Api/Sonstellation.Api.csproj -c Release -o /app -p:UseAppHost=false \
      -p:OpenApiGenerateDocumentsOnBuild=false

# Chiseled runtime: no shell, no package manager, non-root user by default (NFR-05).
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Sonstellation.Api.dll"]
