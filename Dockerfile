FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY VisitorTracking.Api.csproj .
RUN dotnet restore VisitorTracking.Api.csproj
COPY . .
RUN dotnet publish VisitorTracking.Api.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime-base
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "VisitorTracking.Api.dll"]

FROM runtime-base AS published
COPY . .

FROM runtime-base AS runtime
COPY --from=build /app .
