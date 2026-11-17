#!/usr/bin/env bash
# Creates one bucket, one queue and one secret, restarts the emulator, and lists what is left.
# Covers floci (default storage), floci (persistent storage on a volume) and the AWS emulator.
source "$(dirname "$0")/common.sh"

FLOCI_VOLUME="cmp-floci-data"

seed() {
  "$1" aws s3api create-bucket --bucket restart-bucket >/dev/null
  "$1" aws s3api put-object --bucket restart-bucket --key kept.txt --body "$REPO_ROOT/nuget.config" >/dev/null
  "$1" aws sqs create-queue --queue-name restart-queue >/dev/null
  "$1" aws secretsmanager create-secret --name restart-secret --secret-string kept >/dev/null
}

report() {
  echo "buckets: $("$1" aws s3api list-buckets --query 'length(Buckets)' --output text 2>&1)"
  local objects
  objects=$("$1" aws s3api list-objects-v2 --bucket restart-bucket \
    --query 'length(Contents || `[]`)' --output text 2>&1 | tail -1 || true)
  echo "objects in restart-bucket: $objects"
  echo "queues: $("$1" aws sqs list-queues --query 'length(QueueUrls || `[]`)' --output text 2>&1)"
  echo "secrets: $("$1" aws secretsmanager list-secrets --query 'length(SecretList)' --output text 2>&1)"
}

stop_container "$FLOCI_CONTAINER"
stop_container "$AWS_EMULATOR_CONTAINER"

echo "=== floci, default storage"
start_floci; wait_healthy floci_healthy
seed floci_cli_env; echo "-- before restart"; report floci_cli_env
stop_container "$FLOCI_CONTAINER"; start_floci; wait_healthy floci_healthy
echo "-- after restart"; report floci_cli_env
stop_container "$FLOCI_CONTAINER"

echo "=== floci, FLOCI_STORAGE_MODE=persistent on a docker volume"
docker volume rm "$FLOCI_VOLUME" >/dev/null 2>&1 || true
start_floci -e FLOCI_STORAGE_MODE=persistent -v "$FLOCI_VOLUME:/app/data"; wait_healthy floci_healthy
seed floci_cli_env; echo "-- before restart"; report floci_cli_env
stop_container "$FLOCI_CONTAINER"
start_floci -e FLOCI_STORAGE_MODE=persistent -v "$FLOCI_VOLUME:/app/data"; wait_healthy floci_healthy
echo "-- after restart"; report floci_cli_env
stop_container "$FLOCI_CONTAINER"
docker volume rm "$FLOCI_VOLUME" >/dev/null

echo "=== aws-emulator"
rm -rf "$AWS_EMULATOR_FILES"
start_aws_emulator; wait_healthy aws_emulator_healthy
seed aws_emulator_cli_env; echo "-- before restart"; report aws_emulator_cli_env
cp "$AWS_EMULATOR_FILES/emulator_credentials" "$STATE_DIR/old_credentials"
cp "$AWS_EMULATOR_FILES/ca.pem" "$STATE_DIR/old_ca.pem"
stop_container "$AWS_EMULATOR_CONTAINER"
echo "files left after clean stop: $(count_emulator_files)"
start_aws_emulator; wait_healthy aws_emulator_healthy
echo "-- after restart"; report aws_emulator_cli_env
echo "-- after restart, with the credentials of the previous run"
aws_emulator_cli_env env AWS_SHARED_CREDENTIALS_FILE="$STATE_DIR/old_credentials" \
  aws sqs list-queues 2>&1 | tail -1 || true
echo "-- after restart, with the certificate of the previous run"
aws_emulator_cli_env env AWS_CA_BUNDLE="$STATE_DIR/old_ca.pem" aws sqs list-queues 2>&1 | tail -1 | cut -c1-200 || true
rm -f "$STATE_DIR/old_credentials" "$STATE_DIR/old_ca.pem"
stop_container "$AWS_EMULATOR_CONTAINER"
