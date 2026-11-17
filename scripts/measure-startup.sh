#!/usr/bin/env bash
# Measures time from `docker run` to the first healthy response, N times per emulator.
# Also records the fingerprint of the certificate and access key the AWS emulator generates on each start.
# Usage: scripts/measure-startup.sh [runs]
source "$(dirname "$0")/common.sh"

runs="${1:-10}"
out="$RAW_DIR/startup.csv"
now_ms() { perl -MTime::HiRes=time -e 'printf "%d\n", time*1000'; }

stop_container "$FLOCI_CONTAINER"
stop_container "$AWS_EMULATOR_CONTAINER"
echo "emulator,run,ms_to_healthy,ca_sha256,access_key_sha256" > "$out"

for i in $(seq "$runs"); do
  start=$(now_ms); start_floci; wait_healthy floci_healthy; end=$(now_ms)
  echo "floci,$i,$((end - start)),," >> "$out"
  stop_container "$FLOCI_CONTAINER"

  rm -rf "$AWS_EMULATOR_FILES"
  start=$(now_ms); start_aws_emulator; wait_healthy aws_emulator_healthy; end=$(now_ms)
  ca=$(shasum -a 256 "$AWS_EMULATOR_FILES/ca.pem" | cut -c1-16)
  key=$(grep aws_access_key_id "$AWS_EMULATOR_FILES/emulator_credentials" | shasum -a 256 | cut -c1-16)
  echo "aws-emulator,$i,$((end - start)),$ca,$key" >> "$out"
  stop_container "$AWS_EMULATOR_CONTAINER"
  echo "after clean stop, files left: $(count_emulator_files)" >> "$RAW_DIR/startup-files-after-stop.txt"
done

cat "$out"
