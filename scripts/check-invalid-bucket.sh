#!/usr/bin/env bash
# Cross-checks the invalid bucket name case with the AWS CLI instead of the .NET SDK.
source "$(dirname "$0")/common.sh"
set +e
name="Invalid_Bucket_$RANDOM"
echo "== floci: create-bucket $name"
floci_cli_env aws s3api create-bucket --bucket "$name" 2>&1; echo "exit=$?"
floci_cli_env aws s3api list-buckets --query "Buckets[?Name=='$name'].Name" --output text 2>&1
echo "== aws-emulator: create-bucket $name"
aws_emulator_cli_env aws s3api create-bucket --bucket "$name" 2>&1; echo "exit=$?"
