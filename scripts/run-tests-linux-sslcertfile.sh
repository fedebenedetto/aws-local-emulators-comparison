#!/usr/bin/env bash
# Control for the SSL_CERT_FILE instruction of the user guide: runs the same suite from a Linux
# container that shares the network namespace of the running AWS emulator container.
source "$(dirname "$0")/common.sh"

label="aws-emulator-sslcertfile-linux"
set +e
docker run --rm --network "container:$AWS_EMULATOR_CONTAINER" \
  -v "$REPO_ROOT:/src:ro" -v "$AWS_EMULATOR_FILES:/emulator-files:ro" -v "$RAW_DIR:/out" \
  -e EMULATOR_NAME=aws-emulator -e EMULATOR_ENDPOINT_URL="$AWS_EMULATOR_ENDPOINT" \
  -e EMULATOR_CREDENTIALS_FILE=/emulator-files/emulator_credentials \
  -e SSL_CERT_FILE=/emulator-files/ca.pem -e AWS_REGION=us-east-1 -e AWS_EC2_METADATA_DISABLED=true \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  bash -c "cp -r /src/tests /src/nuget.config /tmp/ && cd /tmp/tests/EmulatorComparison.Tests && rm -rf bin obj \
    && dotnet test --logger 'trx;LogFileName=/out/$label.trx' --results-directory /out" > "$RAW_DIR/$label.log" 2>&1
code=$?
set -e
echo "dotnet test (linux, SSL_CERT_FILE) exit=$code"
grep -E "Passed!|Failed!|Superado|Con error!" "$RAW_DIR/$label.log" | tail -1 || true
