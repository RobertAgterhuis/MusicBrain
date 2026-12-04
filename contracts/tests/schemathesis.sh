#!/usr/bin/env sh
# Contract tests (ADR 0010, ADR 0013): Schemathesis 4.35.0 (pinned digest) against a running API, for the operations implemented so far.
# Operations still answering 501 (later phases) are excluded until their phase. Deterministic: fixed seed.
#   API=http://host.docker.internal:8080 contracts/tests/schemathesis.sh      (from the repo root; the API needs data: fixture or full dump)
set -eu
API="${API:-http://host.docker.internal:8080}"
IMPLEMENTED='^/api/v1/(search|artists/\{mbid\}(/neighborhood)?)$'
MSYS_NO_PATHCONV=1 docker run --rm -v "$(pwd)/contracts:/c:ro" \
  schemathesis/schemathesis@sha256:ea0be63919ce3aec1fb4b1a3d26e20981af9696271b71cf23f37e3a7acd7339e \
  run /c/openapi.json --url "$API" --include-path-regex "$IMPLEMENTED" --checks all --max-examples 200 --seed 20261204
