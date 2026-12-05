# Sonstellation API image (ADR 0013). Build context: repository root.
# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:df45bb838cf806ad4436aac1bf2246187824dd6b87c7c6d08b35238a33a57112 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY backend/ backend/
# The build regenerates contracts/openapi.json; inside the image that copy is discarded (CI checks drift on the host).
RUN mkdir -p contracts \
 && dotnet publish backend/src/Sonstellation.Api/Sonstellation.Api.csproj -c Release -o /app -p:UseAppHost=false \
      -p:OpenApiGenerateDocumentsOnBuild=false

# Chiseled runtime: no shell, no package manager, non-root user by default (NFR-05).
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled@sha256:d65614f569196c51b093c6ca79cd15c05ca048ab3b7308add972d04b225500c8 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Sonstellation.Api.dll"]
