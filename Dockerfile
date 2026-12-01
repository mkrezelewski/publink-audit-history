# Stage 1: Build React SPA
FROM node:22-alpine AS frontend-build
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# Stage 2: Build .NET 10 API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend-build
WORKDIR /src
COPY backend/src/Publink.Audit.Api/Publink.Audit.Api.csproj backend/src/Publink.Audit.Api/
RUN dotnet restore backend/src/Publink.Audit.Api/Publink.Audit.Api.csproj
COPY backend/src/Publink.Audit.Api/ backend/src/Publink.Audit.Api/
RUN dotnet publish backend/src/Publink.Audit.Api/Publink.Audit.Api.csproj -c Release -o /app/publish --no-restore

# Stage 3: Minimal non-root runtime serving both API and React SPA
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=backend-build /app/publish ./
COPY --from=frontend-build /src/frontend/dist ./wwwroot

ENV ASPNETCORE_HTTP_PORTS=8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

USER app
ENTRYPOINT ["dotnet", "Publink.Audit.Api.dll"]
