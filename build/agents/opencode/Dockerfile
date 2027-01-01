# OpenCode for a sandbox of the executor. The version is in package.json, the hashes of its content are in package-lock.json.
FROM node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33 AS packages
WORKDIR /packages
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts --no-fund --no-audit
# Only the program: no Node.js, no launcher. For x64 the build that runs on older processors too.
RUN cp "$(find node_modules -path '*-musl/bin/opencode' -type f | sort | head -n 1)" /opencode && chmod 0555 /opencode \
  && mkdir /libraries && cp -L /usr/lib/libstdc++.so.6 /usr/lib/libgcc_s.so.1 /libraries/

FROM alpine:3.23@sha256:469c9ea410b9215eaee7976ba6c0639039b444be8e5d638f7abbada189971eb2
COPY --from=packages /libraries/ /usr/lib/
COPY --from=packages /opencode /usr/local/bin/opencode
COPY --chmod=0555 run.sh /usr/local/bin/run-agent
ENV HOME=/tmp/home \
    OPENCODE_CONFIG=/tmp/config.json \
    OPENCODE_DISABLE_AUTOUPDATE=1 \
    OPENCODE_DISABLE_MODELS_FETCH=1 \
    OPENCODE_DISABLE_LSP_DOWNLOAD=1 \
    OPENCODE_DISABLE_DEFAULT_PLUGINS=1 \
    OPENCODE_DISABLE_EXTERNAL_SKILLS=1 \
    OPENCODE_DISABLE_CLAUDE_CODE=1 \
    OPENCODE_DISABLE_PROJECT_CONFIG=1
USER 65532:65532
ENTRYPOINT ["run-agent"]
