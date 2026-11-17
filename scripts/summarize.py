"""Summarizes the TRX files in results/raw into per-service pass counts and failures."""

import asyncio
import collections
import glob
import os
import sys
import xml.etree.ElementTree as ET

NS: dict[str, str] = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
RAW_DIR: str = os.path.join(os.path.dirname(__file__), "..", "results", "raw")
VALIDATION_AREA: str = "Validation"
SERVICE_NAMES: dict[str, str] = {
    "Sqs": "SQS",
    "S3": "S3",
    "SecretsManager": "Secrets Manager",
    "Iam": "IAM",
}
SERVICE_ORDER: list[str] = ["SQS", "S3", "Secrets Manager", "IAM"]
PASSED_OUTCOME: str = "Passed"
MAX_LISTED_FAILURES: int = 5
MAX_MESSAGE_LENGTH: int = 160


def service_of(test_name: str) -> str:
    parts = test_name.split(".")
    area, method = parts[2], parts[-1]
    if area == VALIDATION_AREA:
        return SERVICE_NAMES[method.split("_")[0]]
    return SERVICE_NAMES[area]


def first_message_line(result: ET.Element) -> str:
    message = result.find(".//t:Message", NS)
    if message is None:
        return ""
    return (message.text or "").strip().splitlines()[0]


def summarize(path: str, root: ET.Element) -> list[str]:
    passed: collections.Counter[str] = collections.Counter()
    total: collections.Counter[str] = collections.Counter()
    failures: list[str] = []
    for result in root.findall(".//t:UnitTestResult", NS):
        name = result.get("testName") or ""
        service = service_of(name)
        total[service] += 1
        if result.get("outcome") == PASSED_OUTCOME:
            passed[service] += 1
            continue
        first_line = first_message_line(result)[:MAX_MESSAGE_LENGTH]
        failures.append(f"    FAIL {name.split('.')[-1]}: {first_line}")
    cells = ", ".join(f"{s} {passed[s]}/{total[s]}" for s in SERVICE_ORDER)
    counts = f"{sum(passed.values())}/{sum(total.values())}"
    lines = [f"{os.path.basename(path)}: {counts} ({cells})"]
    if len(failures) <= MAX_LISTED_FAILURES:
        return lines + ["\n".join(failures)]
    return lines + [f"    {len(failures)} failures, first: {failures[0].strip()}"]


async def main() -> int:
    for path in sorted(glob.glob(os.path.join(RAW_DIR, "*.trx"))):
        tree = await asyncio.to_thread(ET.parse, path)
        print("\n".join(summarize(path, tree.getroot())))
    return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
