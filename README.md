# floci, Ministack and the official AWS local emulator

One integration test suite, run unchanged against three local AWS emulators:

- [floci](https://github.com/floci-io/floci) 2.4.0 (`floci/floci` image, pinned by digest in `scripts/common.sh`)
- [AWS Emulator](https://github.com/aws/aws-emulator) 1.0.337, the official one (image built locally from the
  Dockerfile in its user guide)
- [Ministack](https://github.com/ministackorg/ministack) 1.6.1 (`ministackorg/ministack` image, pinned by digest in
  `scripts/common.sh`, default settings)

The suite has 35 tests: SQS, S3 and Secrets Manager, plus two IAM policy checks. The target is selected with
environment variables, so no test knows which emulator it is talking to.

## Results

floci and the AWS Emulator were measured on 2026-11-12; Ministack was added on 2026-12-14, on the same Mac,
with the same test code and the same .NET SDK.

| | floci 2.4.0 | AWS Emulator 1.0.337 | Ministack 1.6.1 |
|---|---|---|---|
| Suite (3 runs, same result each time) | 33/35 | 34/35 | 33/35 |
| Suite with opt-in IAM enforcement (1 run) | 34/35 | no such option | 34/35 |

Which tests fail, with default settings:

| Test | floci | AWS Emulator | Ministack |
|---|---|---|---|
| `UserWithDenyPolicy_IsDeniedOnListQueues` | fails | fails | fails |
| `S3_PutBucketWithInvalidName_ThrowsInvalidBucketName` | fails | passes | passes |
| `SecretsManager_CreateWithStringAndBinary_IsRejected` | passes | passes | fails |

- IAM deny: none of the three enforces IAM policies by default. floci
  (`FLOCI_SERVICES_IAM_ENFORCEMENT_ENABLED=true`) and Ministack (`AUTH=true`) have an opt-in flag, and with it the
  test passes.
- Invalid bucket name: floci creates a bucket named `Invalid_Bucket_<n>`; the AWS Emulator answers
  `InvalidBucketName` (`results/raw/invalid-bucket-cli.txt`).
- Secret with both values: Ministack accepts a `CreateSecret` that sets both `SecretString` and `SecretBinary`,
  and returns both on read (`results/raw/ministack-secret-string-and-binary-cli.txt`). The `CreateSecret` API
  reference says "Either SecretString or SecretBinary must have a value, but not both"; the other two emulators
  reject the call.

Startup to the first healthy response, median of 30 starts:

| Session | floci 2.4.0 | AWS Emulator 1.0.337 | Ministack 1.6.1 |
|---|---|---|---|
| 2026-11-12 (`startup-summary.txt`) | 476 ms | 618 ms | not measured |
| 2026-12-14, floci and Ministack interleaved (`startup-summary-2026-12-14.txt`) | 277 ms | not measured | 1147 ms |

The two sessions are not comparable with each other: the same floci image took 476 ms in the first and 277 ms in
the second, so compare only within a row. On 2026-11-12 the floci and AWS Emulator ranges overlap. On 2026-12-14
they do not: the slowest floci start (352 ms) is faster than the fastest Ministack start (1015 ms).

Per-test details are in `results/raw/summary.txt`; the raw `.trx` and `.log` files are next to it.

## What was NOT measured

- **Real AWS.** Nothing here was run against an AWS account. A passing test means the emulator behaved the way
  the test expects AWS to behave, not that it was compared side by side with AWS.
- **Other SDKs.** Only the AWS SDK for .NET (4.1.0) was used, plus the AWS CLI in the `check-*` scripts.
  Other SDKs may hit different code paths.
- **Load.** These are functional tests only: no throughput, latency under load, concurrency or memory
  measurements.
- **Other services.** Only SQS, S3, Secrets Manager and two IAM checks.
- **Other platforms.** Measured on one Apple silicon Mac, plus one run from a Linux container for the TLS
  variant.
- **Ministack beyond the suite.** For Ministack only the suite (3 runs plus the `AUTH=true` run), startup and one
  CLI cross-check were run. The restart, made-up keys and TLS checks were not, and only the default `light` image
  was used (not the `full` one).
- **All three on the same day.** The AWS Emulator image was not rebuilt on 2026-12-14: its Dockerfile downloads
  `LTS/latest`, which would no longer be the 1.0.337 measured here.

## Requirements

- Docker
- .NET SDK 10 (measured with 10.0.100-rc.1)
- AWS CLI v2 (only for the `check-*` scripts)
- Python 3 (only for `scripts/summarize.py`)

## Reproduce from scratch

1. Build the AWS Emulator image. The Dockerfile downloads the `aarch64` package (Apple silicon); on x86_64
   use the x86_64 package from the user guide instead.

   ```bash
   docker build -t aws-emulator-local emulators/aws-emulator
   ```

2. Check which AWS Emulator version you got. The Dockerfile follows the user guide and downloads
   `LTS/latest`, so a later build can install a newer version than the 1.0.337 measured here.

   ```bash
   docker run --rm --entrypoint rpm aws-emulator-local -q aws-emulator
   ```

3. Run everything. This overwrites the files in `results/raw/`.

   ```bash
   bash scripts/run-all.sh
   ```

4. Summarize the `.trx` files.

   ```bash
   python3 scripts/summarize.py > results/raw/summary.txt
   ```

`run-all.sh` measures startup time (30 starts per emulator), runs the suite three times per emulator, runs the
IAM and TLS variants, and checks what survives a restart.

Individual steps:

| Script | What it does |
|---|---|
| `scripts/measure-startup.sh [runs] [output-name]` | Time from `docker run` to first healthy response; `EMULATORS` picks which ones |
| `scripts/run-tests.sh floci\|aws-emulator\|ministack [label]` | Runs the suite against an emulator that is already up |
| `scripts/run-tests-linux-sslcertfile.sh` | Same suite from a Linux container, trusting the CA through `SSL_CERT_FILE` |
| `scripts/check-restart-state.sh` | Seeds a bucket, a queue and a secret, restarts, lists what is left |
| `scripts/check-invalid-bucket.sh` | Cross-checks one validation difference with the AWS CLI |
| `scripts/check-auth.sh` | Sends a request signed with made-up keys to each emulator |
| `scripts/check-secret-string-and-binary.sh` | Cross-checks the Secrets Manager difference of Ministack with the AWS CLI |
| `scripts/summarize.py` | Per-service pass counts and failures from the `.trx` files |

Run the scripts with `bash`, not `source`.

## About the tests

- `Validation/` holds invalid calls that real AWS rejects. An emulator that accepts them hides bugs until
  deploy.
- `Iam/` checks whether an IAM policy created inside the emulator is enforced for a user created there.
- `DeleteSecret_ForceWithoutRecovery_EventuallyThrowsResourceNotFound` polls for up to 10 seconds, because AWS
  documents forced deletion as asynchronous and the secret can stay "marked for deletion" for a moment.
- Constants shared by the tests (AWS error codes, limits, resource name prefixes) live in
  `tests/EmulatorComparison.Tests/Constants/`.

## Notes

- Ports: floci is published on `4599` (not the default `4566`), the AWS emulator on `9297` and Ministack on
  `4598`.
- Credentials: floci and Ministack get the dummy pair `test`/`test`. The AWS emulator generates its own pair on
  every start and the suite reads it from the file the emulator writes. No real AWS credentials are used: the
  scripts unset the `AWS_*` variables and point the SDK and CLI at empty config files.
- `results/raw/startup*.csv` keep only a truncated SHA-256 of each generated certificate and access key id, to
  show they change on every start. The keys themselves are not stored.
- The AWS emulator files (certificate, credentials) are written under `.emulator-state/`, which is ignored
  by git.
- Telemetry of the AWS emulator is turned off (`--telemetry off`).
- Paths in the raw logs were rewritten to `<repo>/...` and `~/.dotnet/...` before publishing. Part of the
  test output is in Spanish because of the machine's locale.

## License

MIT, see `LICENSE`.
