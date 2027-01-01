from collections import deque

from .records import MAX_LINE, SUITE, check_fields, check_value, parse_line, require


class Evidence:
    def __init__(self, profile, digest, run_id):
        self.context = dict(mode=profile["mode"], profileId=profile["profileId"],
                            profileSha256=digest)
        self.suites = profile["suites"]
        self.run_id = run_id
        self.started = False
        self.complete = False
        self.pending = deque(self.expected_rows())

    def expected_rows(self):
        for suite in self.suites:
            guid = suite["modGuid"]
            for check_id in suite["checkIds"]:
                yield "RESULT", dict(modGuid=guid, checkId=check_id, status="PASS",
                                     reasonCode="", detail="")
            count = len(suite["checkIds"])
            yield "SUMMARY", dict(modGuid=guid, passed=count, failed=0, skipped=0,
                                  expected=count)

    def accept(self, kind, record):
        require(not self.complete, "record after COMPLETE")
        require(record.pop("schema") == 2 and record.pop("runId") == self.run_id,
                "wrong schema or run ID")
        if kind == "START":
            self.start(record)
        elif kind == "COMPLETE":
            self.finish(record)
        else:
            self.row(kind, record)

    def start(self, record):
        require(not self.started and record == dict(self.context, sandboxAccepted=True),
                "invalid START")
        self.started = True

    def row(self, kind, record):
        require(self.started and self.pending and self.pending[0] == (kind, record),
                f"failed, unknown or out-of-order {kind}")
        self.pending.popleft()

    def finish(self, record):
        require(record["status"] == "OK", f'run rejected: {record["reasonCode"]}')
        require(self.started and not self.pending, "COMPLETE before all required rows")
        suites = record.pop("suites")
        require(record == dict(self.context, status="OK", reasonCode="", detail="",
                               failedModules=0, exceptions=0), "invalid COMPLETE")
        require(len(suites) == len(self.suites), "wrong number of suites")
        for actual, expected in zip(suites, self.suites, strict=True):
            check_suite(actual, expected)
        self.complete = True


def check_suite(actual, expected):
    check_fields(actual, SUITE)
    for key in ("moduleIds", "methodSignatures"):
        values = actual[key]
        for value in values:
            check_value(value, str)
        require(values == sorted(set(values)), f"unsorted or duplicate {key}")
    require(actual == {key: expected[key] for key in SUITE}, "suite catalog mismatch")


def read_lines(log):
    while raw := log.readline(MAX_LINE + 1):
        yield raw
        while not raw.endswith(b"\n") and len(raw) > MAX_LINE:
            raw = log.readline(MAX_LINE + 1)


def validate(log, evidence):
    failure = None
    for number, raw in enumerate(read_lines(log), 1):
        try:
            record = parse_line(raw)
            if record is not None:
                evidence.accept(*record)
        except (ValueError, RecursionError) as error:
            if failure is None:
                failure = f"line {number}: {error}"
    if failure is not None:
        return failure
    return None if evidence.complete else "missing successful COMPLETE"
