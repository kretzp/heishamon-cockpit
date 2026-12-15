FROM docker.io/library/node:24.20.0-bookworm-slim@sha256:ba849c60be29959425b8734d57b8b4b7d56f98edd9504c9af091d5281095a71e AS frontend
WORKDIR /source/web
COPY web/package.json web/package-lock.json ./
RUN npm install --global npm@11.19.0 && npm ci
COPY web/ ./
COPY Directory.Build.props /source/Directory.Build.props
COPY documentation/RELEASE-NOTES.md /source/documentation/RELEASE-NOTES.md
COPY documentation/release-notes/ /source/documentation/release-notes/
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS backend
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
