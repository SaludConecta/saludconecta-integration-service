# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props SaludConecta.Integration.slnx ./
COPY src/SaludConecta.Integration.Domain/SaludConecta.Integration.Domain.csproj src/SaludConecta.Integration.Domain/
COPY src/SaludConecta.Integration.Application/SaludConecta.Integration.Application.csproj src/SaludConecta.Integration.Application/
COPY src/SaludConecta.Integration.Infrastructure/SaludConecta.Integration.Infrastructure.csproj src/SaludConecta.Integration.Infrastructure/
COPY src/SaludConecta.Integration.Interfaces/SaludConecta.Integration.Interfaces.csproj src/SaludConecta.Integration.Interfaces/
RUN dotnet restore src/SaludConecta.Integration.Interfaces/SaludConecta.Integration.Interfaces.csproj
COPY src/ src/
RUN dotnet publish src/SaludConecta.Integration.Interfaces/SaludConecta.Integration.Interfaces.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "SaludConecta.Integration.Interfaces.dll"]
