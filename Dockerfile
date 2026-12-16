FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .

RUN dotnet tool restore
RUN dotnet tool install --global Microsoft.Web.LibraryManager.Cli --version 3.0.114
ENV PATH="${PATH}:/root/.dotnet/tools"
RUN cd web && libman restore
RUN dotnet restore web/IskoCheck.Web.csproj
RUN dotnet publish web/IskoCheck.Web.csproj -c Release -o /app --no-restore
RUN dotnet ef migrations bundle --project web/IskoCheck.Web.csproj --context AppDbContext --self-contained -r linux-x64 -o /app/efbundle --force

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
RUN printf '#!/bin/sh\nset -e\nif [ -n "$MIGRATIONS_CONNECTION" ]; then /app/efbundle --connection "$MIGRATIONS_CONNECTION"; fi\nexec dotnet IskoCheck.Web.dll\n' > /app/start.sh && chmod +x /app/start.sh /app/efbundle
ENV ASPNETCORE_ENVIRONMENT=Production
ENTRYPOINT ["/app/start.sh"]
