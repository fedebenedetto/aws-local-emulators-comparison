#!/usr/bin/env bash
# Cross-checks with the AWS CLI the one Secrets Manager difference: CreateSecret with SecretString and SecretBinary.
# Ministack must already be running.
source "$(dirname "$0")/common.sh"
set +e
name="cmp-string-and-binary-$RANDOM"

echo "== ministack: create-secret $name with --secret-string and --secret-binary"
ministack_cli_env aws secretsmanager create-secret --name "$name" \
  --secret-string text --secret-binary AQID 2>&1
echo "exit=$?"
echo "== ministack: get-secret-value $name"
ministack_cli_env aws secretsmanager get-secret-value --secret-id "$name" \
  --query '{SecretString: SecretString, SecretBinary: SecretBinary}' 2>&1
echo "exit=$?"
