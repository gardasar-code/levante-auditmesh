# The compiler of TypeScript for a sandbox of the executor. It describes sources and runs none of them: docs/operations/analysis.md
FROM node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33
WORKDIR /opt/analyzer
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts --no-fund --no-audit
COPY --chmod=0555 analyze.mjs ./
RUN ln -s /opt/analyzer/analyze.mjs /usr/local/bin/describe-code
USER 65532:65532
ENTRYPOINT ["describe-code"]
