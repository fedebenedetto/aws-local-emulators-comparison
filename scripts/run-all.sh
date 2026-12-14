#!/usr/bin/env bash
# Full measurement, from scratch. Requires the aws-emulator-local image (see README).
source "$(dirname "$0")/common.sh"
scripts="$REPO_ROOT/scripts"

if [ "${SKIP_STARTUP:-0}" != "1" ]; then
  : > "$RAW_DIR/startup-files-after-stop.txt"
  bash "$scripts/measure-startup.sh" 30
fi

# Fresh instances for the suite.
start_floci; wait_healthy floci_healthy
rm -rf "$AWS_EMULATOR_FILES"; start_aws_emulator; wait_healthy aws_emulator_healthy
start_ministack; wait_healthy ministack_healthy
for i in 1 2 3; do
  bash "$scripts/run-tests.sh" floci "floci-run$i"
  bash "$scripts/run-tests.sh" aws-emulator "aws-emulator-run$i"
  bash "$scripts/run-tests.sh" ministack "ministack-run$i"
done

# TLS trust: the user guide says SSL_CERT_FILE is enough for the AWS SDK for .NET.
TRUST_MODE=ssl-cert-file bash "$scripts/run-tests.sh" aws-emulator aws-emulator-sslcertfile-macos
bash "$scripts/run-tests-linux-sslcertfile.sh"

bash "$scripts/check-invalid-bucket.sh" > "$RAW_DIR/invalid-bucket-cli.txt" 2>&1 || true
bash "$scripts/check-auth.sh" > "$RAW_DIR/auth-madeup-keys.txt" 2>&1 || true

# IAM: floci and Ministack have an opt-in enforcement flag; the AWS emulator has no equivalent option.
stop_container "$FLOCI_CONTAINER"
start_floci -e FLOCI_SERVICES_IAM_ENFORCEMENT_ENABLED=true; wait_healthy floci_healthy
bash "$scripts/run-tests.sh" floci floci-iam-enforcement
stop_container "$MINISTACK_CONTAINER"
start_ministack -e AUTH=true; wait_healthy ministack_healthy
bash "$scripts/run-tests.sh" ministack ministack-iam-enforcement

bash "$scripts/check-restart-state.sh" > "$RAW_DIR/restart-state.txt" 2>&1
stop_container "$FLOCI_CONTAINER"
stop_container "$AWS_EMULATOR_CONTAINER"
stop_container "$MINISTACK_CONTAINER"
echo "done"
