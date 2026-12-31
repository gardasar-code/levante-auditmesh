# Tests with the runner of Node.js. It needs no packages. Start from it when your tests do: docs/operations/tests.md
FROM node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33
COPY --chmod=0555 run.sh /usr/local/bin/run-tests
USER 65532:65532
ENTRYPOINT ["run-tests"]
