FROM docker.io/library/node:24.20.0-bookworm-slim@sha256:ba849c60be29959425b8734d57b8b4b7d56f98edd9504c9af091d5281095a71e AS frontend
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

FROM frontend AS notices
WORKDIR /source
COPY tools/collect-third-party.mjs tools/
COPY third-party-supplements/ third-party-supplements/
COPY --from=backend /publish/Cockpit.Web.deps.json /notices/
RUN --mount=type=bind,from=backend,source=/root/.nuget/packages,target=/packages \
    NUGET_PACKAGES=/packages node tools/collect-third-party.mjs /notices

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:db6fcdd710c211641d62440426fc18c60a374901a3d50a9861efb033d09dfd5c AS runtime
WORKDIR /app
COPY --from=backend /publish/ ./
COPY LICENSE COPYRIGHT THIRD-PARTY-NOTICES.md ./
COPY --from=notices /notices/third-party/ third-party/
COPY third-party/Waermewacht-LICENSE.txt third-party/
COPY packaging/container-entrypoint.sh /usr/local/bin/cockpit-entrypoint
RUN mkdir /data && chown app:app /data \
    && chmod 755 /usr/local/bin/cockpit-entrypoint
ENV HOME=/data
USER $APP_UID
EXPOSE 5080
ENTRYPOINT ["/bin/sh", "/usr/local/bin/cockpit-entrypoint"]
