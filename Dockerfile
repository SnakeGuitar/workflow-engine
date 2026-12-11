# The build stages run on the machine's own architecture. The output is portable, so it runs on x64 (Azure virtual machine) and arm64 (Raspberry Pi 5).
FROM --platform=$BUILDPLATFORM node:24-alpine AS web
WORKDIR /web
COPY src/web/package.json src/web/package-lock.json ./
RUN npm ci
COPY src/web ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY . .
RUN dotnet publish src/WorkflowEngine.Api -c Release -o /out/app -p:UseAppHost=false \
 && dotnet publish src/WorkflowEngine.Simulator -c Release -o /out/simulator -p:UseAppHost=false \
 && mkdir /out/keys

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS simulator
WORKDIR /app
COPY --from=build /out/simulator ./
USER $APP_UID
ENTRYPOINT ["dotnet", "WorkflowEngine.Simulator.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS app
WORKDIR /app
COPY --from=build /out/app ./
COPY --from=web /web/dist ./wwwroot
# 1654 is the user of the .NET images. It must be able to write the encryption keys.
COPY --from=build --chown=1654:1654 /out/keys /keys
USER $APP_UID
ENTRYPOINT ["dotnet", "WorkflowEngine.Api.dll"]
