#!/usr/bin/env bash
# Runs the whole suite against one emulator, which must already be running.
# Usage: scripts/run-tests.sh floci|aws-emulator|ministack [label]
source "$(dirname "$0")/common.sh"

target="$1"
label="${2:-$target}"
case "$target" in
  floci)
    export EMULATOR_NAME=floci EMULATOR_ENDPOINT_URL="$FLOCI_ENDPOINT"
    unset EMULATOR_CREDENTIALS_FILE EMULATOR_CA_FILE
    ;;
  ministack)
    export EMULATOR_NAME=ministack EMULATOR_ENDPOINT_URL="$MINISTACK_ENDPOINT"
    unset EMULATOR_CREDENTIALS_FILE EMULATOR_CA_FILE
    ;;
  aws-emulator)
    export EMULATOR_NAME=aws-emulator EMULATOR_ENDPOINT_URL="$AWS_EMULATOR_ENDPOINT"
    export EMULATOR_CREDENTIALS_FILE="$AWS_EMULATOR_FILES/emulator_credentials"
    if [ "${TRUST_MODE:-custom-root}" = "custom-root" ]; then
      export EMULATOR_CA_FILE="$AWS_EMULATOR_FILES/ca.pem"
    else
      # What the user guide prescribes for the AWS SDK for .NET.
      unset EMULATOR_CA_FILE
      export SSL_CERT_FILE="$AWS_EMULATOR_FILES/ca.pem"
    fi
    ;;
  *) echo "unknown target $target" >&2; exit 2 ;;
esac

# Isolate the SDK from the personal ~/.aws files and any real credentials.
unset AWS_ACCESS_KEY_ID AWS_SECRET_ACCESS_KEY AWS_SESSION_TOKEN AWS_PROFILE AWS_ENDPOINT_URL
export AWS_REGION=us-east-1 AWS_DEFAULT_REGION=us-east-1 AWS_EC2_METADATA_DISABLED=true
export AWS_CONFIG_FILE="$STATE_DIR/empty-aws-config" AWS_SHARED_CREDENTIALS_FILE="$STATE_DIR/empty-aws-credentials"
: > "$AWS_CONFIG_FILE"; : > "$AWS_SHARED_CREDENTIALS_FILE"

cd "$REPO_ROOT/tests/EmulatorComparison.Tests"
set +e
dotnet test --logger "trx;LogFileName=$RAW_DIR/$label.trx" --results-directory "$RAW_DIR" > "$RAW_DIR/$label.log" 2>&1
code=$?
set -e
echo "dotnet test exit=$code (log: results/raw/$label.log)"
# The dotnet CLI prints its summary in the machine locale, so the pattern covers English and Spanish.
summary_pattern="^(Passed|Failed|Total|Correctas|Con error|Total de pruebas)|Superado|Con errores"
grep -E "$summary_pattern" "$RAW_DIR/$label.log" | tail -3 || true
exit 0
