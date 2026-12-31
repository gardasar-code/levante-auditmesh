# Codex CLI for a sandbox of the executor. The version is in package.json, the hashes of its content are in package-lock.json.
FROM node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33 AS packages
WORKDIR /packages
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts --no-fund --no-audit
# Only the program: no Node.js, no launcher that could look for updates.
RUN cp "$(find node_modules/@openai -path '*/vendor/*' -name codex -type f)" /codex && chmod 0555 /codex

FROM alpine:3.23@sha256:469c9ea410b9215eaee7976ba6c0639039b444be8e5d638f7abbada189971eb2
COPY --from=packages /codex /usr/local/bin/codex
COPY config.toml /etc/codex/config.toml
COPY --chmod=0555 run.sh /usr/local/bin/run-agent
USER 65532:65532
ENTRYPOINT ["run-agent"]
