#!/usr/bin/env bash
# Sends a request signed with made-up keys to each emulator.
source "$(dirname "$0")/common.sh"
set +e
MADE_UP_KEY_ID="AKIAMADEUPMADEUP0000"
MADE_UP_SECRET="made-up-secret"

echo "== floci with made-up keys"
floci_cli_env env AWS_ACCESS_KEY_ID="$MADE_UP_KEY_ID" AWS_SECRET_ACCESS_KEY="$MADE_UP_SECRET" \
  aws sqs list-queues --query 'length(QueueUrls || `[]`)' --output text 2>&1; echo "exit=$?"
echo "== aws-emulator with made-up keys"
aws_emulator_cli_env env AWS_SHARED_CREDENTIALS_FILE=/dev/null \
  AWS_ACCESS_KEY_ID="$MADE_UP_KEY_ID" AWS_SECRET_ACCESS_KEY="$MADE_UP_SECRET" \
  aws sqs list-queues 2>&1; echo "exit=$?"
