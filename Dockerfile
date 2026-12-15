FROM docker.io/library/node:26.15.0-bookworm-slim@sha256:4a5807762790d6e489c993634938788d597859e636be4c5219f4f3690119ba2f AS frontend
WORKDIR /source/web
COPY web/package.json web/package-lock.json ./
RUN npm install --global npm@11.19.0 && npm ci
COPY web/ ./
COPY Directory.Build.props /source/Directory.Build.props
COPY documentation/RELEASE-NOTES.md /source/documentation/RELEASE-NOTES.md
COPY documentation/release-notes/ /source/documentation/release-notes/
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0.404@sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff AS backend
WORKDIR /source
COPY global.json Directory.Build.props NuGet.Config ./
COPY src/ src/
COPY tools/Cockpit.Simulator/ tools/Cockpit.Simulator/
COPY --from=frontend /source/src/Cockpit.Web/wwwroot/ src/Cockpit.Web/wwwroot/
RUN dotnet publish src/Cockpit.Web/Cockpit.Web.csproj -c Release \
    --self-contained false -p:RestoreLockedMode=true -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:db6fcdd710c211641d62440426fc18c60a374901a3d50a9861efb033d09dfd5c AS runtime
WORKDIR /app
COPY --from=backend /publish/ ./
COPY LICENSE COPYRIGHT THIRD-PARTY-NOTICES.md ./
COPY third-party/ third-party/
COPY packaging/container-entrypoint.sh /usr/local/bin/cockpit-entrypoint
RUN mkdir /data && chown app:app /data \
    && chmod 755 /usr/local/bin/cockpit-entrypoint
ENV HOME=/data
USER $APP_UID
EXPOSE 5080
ENTRYPOINT ["/bin/sh", "/usr/local/bin/cockpit-entrypoint"]
