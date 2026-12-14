#!/usr/bin/env bash
# Shared settings for all three emulators. Ports avoid 4566 on purpose (often taken by another local stack).
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RAW_DIR="$REPO_ROOT/results/raw"
STATE_DIR="$REPO_ROOT/.emulator-state"

FLOCI_IMAGE="floci/floci@sha256:5ee85db604c4aa74ac76e07ea5cc83086f37bb472bf3dbb97e34019e48efae9c" # 2.4.0
FLOCI_CONTAINER="cmp-floci"
FLOCI_PORT=4599
FLOCI_ENDPOINT="http://127.0.0.1:$FLOCI_PORT"

AWS_EMULATOR_IMAGE="aws-emulator-local" # built from emulators/aws-emulator/Dockerfile
AWS_EMULATOR_CONTAINER="cmp-aws-emulator"
AWS_EMULATOR_PORT=9297
AWS_EMULATOR_ENDPOINT="https://127.0.0.1:$AWS_EMULATOR_PORT"
AWS_EMULATOR_HOME="$STATE_DIR/home"
AWS_EMULATOR_FILES="$AWS_EMULATOR_HOME/.aws/emulator/$AWS_EMULATOR_PORT"

MINISTACK_IMAGE="ministackorg/ministack@sha256:6399e034469c01f0fe18149a79f0de2129dc1b2a40f59d42462ae2b85b2416f0" # 1.6.1
MINISTACK_CONTAINER="cmp-ministack"
MINISTACK_PORT=4598
MINISTACK_ENDPOINT="http://127.0.0.1:$MINISTACK_PORT"

mkdir -p "$RAW_DIR" "$AWS_EMULATOR_HOME/.aws/emulator"

start_floci() {
  # FLOCI_BASE_URL makes returned QueueUrls point at the remapped port instead of localhost:4566.
  docker run -d --rm --name "$FLOCI_CONTAINER" -p "127.0.0.1:$FLOCI_PORT:4566" \
    -e FLOCI_BASE_URL="$FLOCI_ENDPOINT" "$@" "$FLOCI_IMAGE" >/dev/null
}

start_aws_emulator() {
  # Same flags as the user guide's Docker page, detached, with HOME pointed at a repo-local folder.
  docker run -d --rm --name "$AWS_EMULATOR_CONTAINER" --memory=2g --memory-swap=2g \
    -p "127.0.0.1:$AWS_EMULATOR_PORT:$AWS_EMULATOR_PORT" \
    -e HOME="$AWS_EMULATOR_HOME" -v "$AWS_EMULATOR_HOME/.aws/emulator:$AWS_EMULATOR_HOME/.aws/emulator" \
    "$AWS_EMULATOR_IMAGE" -p "$AWS_EMULATOR_PORT" --telemetry off "$@" >/dev/null
}

start_ministack() {
  # Default image settings. Returned QueueUrls already follow the request's Host header, so no base URL is set.
  docker run -d --rm --name "$MINISTACK_CONTAINER" -p "127.0.0.1:$MINISTACK_PORT:4566" \
    "$@" "$MINISTACK_IMAGE" >/dev/null
}

stop_container() {
  docker stop -t 10 "$1" >/dev/null 2>&1 || true
  while docker inspect "$1" >/dev/null 2>&1; do sleep 0.2; done
}

floci_healthy() {
  [ "$(curl -s -o /dev/null -w '%{http_code}' "$FLOCI_ENDPOINT/_floci/health")" = "200" ]
}

aws_emulator_healthy() {
  [ -f "$AWS_EMULATOR_FILES/ca.pem" ] &&
    [ "$(curl -s --cacert "$AWS_EMULATOR_FILES/ca.pem" "$AWS_EMULATOR_ENDPOINT/__admin/health")" = "ok" ]
}

ministack_healthy() {
  [ "$(curl -s -o /dev/null -w '%{http_code}' "$MINISTACK_ENDPOINT/_ministack/health")" = "200" ]
}

wait_healthy() {
  local check="$1" deadline=$((SECONDS + 120))
  until "$check"; do
    if [ "$SECONDS" -ge "$deadline" ]; then
      echo "timeout waiting for $check" >&2
      return 1
    fi
    sleep 0.05
  done
}

count_emulator_files() {
  ls "$AWS_EMULATOR_FILES" 2>/dev/null | wc -l | tr -d ' '
}

# Environment for the AWS CLI against each emulator.
floci_cli_env() {
  env -u AWS_PROFILE -u AWS_SESSION_TOKEN AWS_ACCESS_KEY_ID=test AWS_SECRET_ACCESS_KEY=test \
    AWS_REGION=us-east-1 AWS_DEFAULT_REGION=us-east-1 AWS_ENDPOINT_URL="$FLOCI_ENDPOINT" \
    AWS_CONFIG_FILE=/dev/null AWS_SHARED_CREDENTIALS_FILE=/dev/null "$@"
}

ministack_cli_env() {
  env -u AWS_PROFILE -u AWS_SESSION_TOKEN AWS_ACCESS_KEY_ID=test AWS_SECRET_ACCESS_KEY=test \
    AWS_REGION=us-east-1 AWS_DEFAULT_REGION=us-east-1 AWS_ENDPOINT_URL="$MINISTACK_ENDPOINT" \
    AWS_CONFIG_FILE=/dev/null AWS_SHARED_CREDENTIALS_FILE=/dev/null "$@"
}

aws_emulator_cli_env() {
  env -u AWS_ACCESS_KEY_ID -u AWS_SECRET_ACCESS_KEY -u AWS_SESSION_TOKEN -u AWS_PROFILE \
    AWS_ENDPOINT_URL="$AWS_EMULATOR_ENDPOINT" \
    AWS_SHARED_CREDENTIALS_FILE="$AWS_EMULATOR_FILES/emulator_credentials" \
    AWS_CONFIG_FILE="$AWS_EMULATOR_FILES/config" AWS_CA_BUNDLE="$AWS_EMULATOR_FILES/ca.pem" \
    AWS_EC2_METADATA_DISABLED=true AWS_DISABLE_HOST_PREFIX_INJECTION=true \
    AWS_REGION=us-east-1 AWS_DEFAULT_REGION=us-east-1 "$@"
}
