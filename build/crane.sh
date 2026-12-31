#!/usr/bin/env bash
# Runs crane, which computes the digest of an image without an engine and copies it into a registry. Pinned by digest, updated by hand.
# Usage: build/crane.sh <directory for /work, read-only> <arguments of crane>
# RELEASE_NETWORK: network of the container. "none" is enough for a digest.
set -euo pipefail

options=(--rm --read-only --cap-drop ALL --user "$(id -u):$(id -g)" --network "${RELEASE_NETWORK:-bridge}" --volume "$1:/work:ro" --tmpfs /tmp)
if [[ -n "${RELEASE_LOGIN:-}" ]]; then
  options+=(--env DOCKER_CONFIG=/login --volume "$RELEASE_LOGIN:/login:ro")
fi
exec docker run "${options[@]}" gcr.io/go-containerregistry/crane:v0.22.1@sha256:1f968817b95790bed063f71175aa6b8ff879fa17064020415f3e18bb6e6a36e1 "${@:2}"
