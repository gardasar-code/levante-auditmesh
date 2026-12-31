# Claude Code for a sandbox of the executor. The version is in package.json, the hashes of its content are in package-lock.json.
FROM node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33 AS packages
WORKDIR /packages
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts --no-fund --no-audit
# Only the program: no Node.js, no launcher that could look for updates.
RUN cp "$(find node_modules/@anthropic-ai -path '*-musl/*' -name claude -type f)" /claude && chmod 0555 /claude

FROM alpine:3.23@sha256:469c9ea410b9215eaee7976ba6c0639039b444be8e5d638f7abbada189971eb2
COPY --from=packages /claude /usr/local/bin/claude
COPY --chmod=0555 run.sh /usr/local/bin/run-agent
# The queue repeats, not the program: only it knows about budgets and limits.
ENV ANTHROPIC_BASE_URL=http://provider:8080 \
    CLAUDE_CONFIG_DIR=/tmp/claude \
    CLAUDE_CODE_MAX_RETRIES=0 \
    CLAUDE_CODE_DISABLE_NONSTREAMING_FALLBACK=1 \
    MAX_STRUCTURED_OUTPUT_RETRIES=2 \
    CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1 \
    DISABLE_AUTOUPDATER=1 \
    DISABLE_TELEMETRY=1 \
    DISABLE_ERROR_REPORTING=1
USER 65532:65532
ENTRYPOINT ["run-agent"]
