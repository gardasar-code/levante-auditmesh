# The images of an installation: host, executor and portal. Built by deploy/build.sh from the root of the repository.
# Base images are pinned by digest and updated by hand together with global.json and package.json.

FROM mcr.microsoft.com/dotnet/sdk:11.0.101-alpine3.24@sha256:92a0af16d2c12d44bcbac29e985153764654e7242a42f3627cb5e03aa0a71a73 AS dotnet
WORKDIR /repository
COPY global.json nuget.config Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src src
# There is no git history here: the version comes from outside.
ARG VERSION
ENV MinVerVersionOverride=$VERSION CI=true DOTNET_CLI_TELEMETRY_OPTOUT=true
RUN --mount=type=cache,id=auditmesh-nuget,target=/root/.nuget/packages \
    dotnet publish src/AuditMesh.Host -c Release -o /publish/host -p:UseAppHost=false && \
    dotnet publish src/AuditMesh.Executor -c Release -o /publish/executor -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1-alpine3.24@sha256:2ed709f1f77e0d3fd033bbf28d8b183ad636e0fe7aae11eb6a58c78b5d5ea11c AS runtime
WORKDIR /app
# The base image is fixed, corrections of its packages are not in it yet.
RUN apk upgrade --no-cache
# No diagnostic port: the file system is read-only and nobody attaches to a container.
ENV DOTNET_EnableDiagnostics=0 HOME=/tmp

FROM runtime AS host
# git reads the sources. Languages and time zones as on the machines where the tests run.
RUN apk add --no-cache git openssh-client-default tzdata icu-libs icu-data-full && \
    install -d -o "$APP_UID" -g "$APP_UID" /data/cache /data/artifacts
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
COPY --from=dotnet /publish/host .
ARG VERSION
ARG REVISION=unknown
LABEL org.opencontainers.image.version=$VERSION org.opencontainers.image.revision=$REVISION org.opencontainers.image.source=https://github.com/gardasar-code/levante-auditmesh org.opencontainers.image.licenses=Apache-2.0
USER $APP_UID
ENTRYPOINT ["dotnet", "/app/Levante.AuditMesh.Host.dll"]

# The gateway of a job and the check of the isolation run from this image too.
FROM runtime AS executor
RUN install -d -o "$APP_UID" -g "$APP_UID" /data/state
COPY --from=dotnet /publish/executor .
ARG VERSION
ARG REVISION=unknown
LABEL org.opencontainers.image.version=$VERSION org.opencontainers.image.revision=$REVISION org.opencontainers.image.source=https://github.com/gardasar-code/levante-auditmesh org.opencontainers.image.licenses=Apache-2.0
USER $APP_UID
ENTRYPOINT ["dotnet", "/app/Levante.AuditMesh.Executor.dll"]

FROM node:26.15.1-alpine3.24@sha256:dd6f241b9c59c6b93629e3b597f4581a834bce342b9834a68cd6cb264abe113f AS node
WORKDIR /portal

FROM node AS next
ENV NEXT_TELEMETRY_DISABLED=1
COPY src/AuditMesh.Portal/package.json src/AuditMesh.Portal/package-lock.json ./
RUN --mount=type=cache,id=auditmesh-npm,target=/root/.npm npm ci --no-fund --no-audit
COPY src/AuditMesh.Portal ./
RUN npm run build

FROM node AS portal
# The server needs neither npm nor what npm brings along.
RUN apk upgrade --no-cache && rm -r /usr/local/lib/node_modules/npm /usr/local/bin/npm /usr/local/bin/npx
COPY --from=next /portal/.next/standalone ./
COPY --from=next /portal/.next/static .next/static
ENV NODE_ENV=production NEXT_TELEMETRY_DISABLED=1 HOSTNAME=0.0.0.0 PORT=3000
ARG VERSION
ARG REVISION=unknown
LABEL org.opencontainers.image.version=$VERSION org.opencontainers.image.revision=$REVISION org.opencontainers.image.source=https://github.com/gardasar-code/levante-auditmesh org.opencontainers.image.licenses=Apache-2.0
USER node
ENTRYPOINT ["node", "server.js"]
