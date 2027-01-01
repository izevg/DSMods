#!/usr/bin/env python3
"""Require one fresh, nonempty, all-passing receipt per expected xUnit project."""

import argparse
from collections import Counter
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

TRX = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
MANDATORY = Path(__file__).with_name("mandatory.json")


def read_receipt(path):
    document = ET.parse(path)
    counters = document.find("./t:ResultSummary/t:Counters", TRX)
    if counters is None:
        raise ValueError(f"no counters in {path.name}")
    total = int(counters.attrib["total"])
    results = document.findall("./t:Results/t:UnitTestResult", TRX)
    if total < 1 or len(results) != total or any(result.attrib["outcome"] != "Passed" for result in results):
        raise ValueError(f"{path.name} must contain at least one result and every test must pass")
    if int(counters.attrib["executed"]) != total or int(counters.attrib["passed"]) != total:
        raise ValueError(f"unexpected execution counts in {path.name}")
    tests = document.findall("./t:TestDefinitions/t:UnitTest", TRX)
    assemblies = {Path(test.attrib["storage"]).name.casefold() for test in tests}
    if len(assemblies) != 1:
        raise ValueError(f"expected one test assembly in {path.name}, found {sorted(assemblies)}")
    return assemblies.pop(), validate_outcomes(path, tests, results)


def unique_attribute(nodes, attribute, path):
    identifiers = {node.attrib[attribute] for node in nodes}
    if not all(identifiers) or len(identifiers) != len(nodes):
        raise ValueError(f"{path.name} has missing or duplicate {attribute}")
    return identifiers


def validate_outcomes(path, tests, results):
    test_ids = unique_attribute(tests, "id", path)
    names = Counter(test.attrib["name"] for test in tests)
    executions = unique_attribute(results, "executionId", path)
    result_ids = unique_attribute(results, "testId", path)
    if result_ids != test_ids:
        raise ValueError(f"{path.name} has outcomes without matching definitions or definitions without outcomes")
    defined = {test.attrib["id"]: test.attrib["name"] for test in tests}
    if any(defined[result.attrib["testId"]] != result.attrib["testName"] for result in results):
        raise ValueError(f"{path.name} has mismatched outcome names")
    return names, len(results), executions


def verify_receipts(results, expected):
    seen = {}
    for path in sorted(results.glob("*.trx")):
        name, (names, total, _) = read_receipt(path)
        if name in seen:
            raise ValueError(f"duplicate receipt for {name}")
        require_scenarios(name, names, expected)
        seen[name] = total
    if seen.keys() != expected.keys():
        missing = sorted(expected - seen.keys())
        unexpected = sorted(seen.keys() - expected)
        raise ValueError(f"test projects differ: missing={missing}, unexpected={unexpected}")
    return seen


def verify_isolated_receipts(results, expected):
    (assembly,) = expected
    executed = Counter()
    identifiers = set()
    for path in sorted(results.glob("*.trx")):
        name, (names, count, executions) = read_receipt(path)
        if name != assembly or count != 1:
            raise ValueError(f"expected one isolated result for {assembly} in {path.name}")
        if identifiers & executions:
            raise ValueError(f"duplicate executionId across isolated receipts in {path.name}")
        identifiers.update(executions)
        executed.update(names)
    require_scenarios(assembly, executed, expected)
    if executed.keys() != set(expected[assembly]):
        raise ValueError(f"unexpected isolated scenarios in {assembly}")
    return {assembly: executed.total()}


def require_scenarios(assembly, names, expected):
    mandatory = expected.get(assembly, ())
    missing = [scenario for scenario in mandatory if names[scenario] == 0]
    if missing:
        raise ValueError(f"{assembly} missing mandatory scenarios: {sorted(missing)}")
    repeated = [scenario for scenario in mandatory if names[scenario] > 1]
    if repeated:
        raise ValueError(f"{assembly} duplicate mandatory outcomes: {sorted(repeated)}")


def expected_scenarios(lane):
    scenarios = json.loads(MANDATORY.read_text(encoding="utf-8"))
    if lane == "full":
        return scenarios["pure"] | scenarios["shipping"]
    return scenarios[lane]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "lane",
        choices=("pure", "full", "customitems"),
        help="customitems selects the optional locked real-binary qualification",
    )
    parser.add_argument("results", type=Path)
    args = parser.parse_args()
    try:
        verify = verify_isolated_receipts if args.lane == "customitems" else verify_receipts
        passed = verify(args.results, expected_scenarios(args.lane))
    except (OSError, ET.ParseError, ValueError, KeyError) as error:
        print(f"Test result verification failed: {error}", file=sys.stderr)
        return 1
    print(f"Verified {sum(passed.values())} passing test results in {len(passed)} projects.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
