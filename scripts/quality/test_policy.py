"""Regression tests for the offline repository quality gates."""

import importlib
import os
from pathlib import Path
import runpy
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch


QUALITY = Path(__file__).resolve().parent
check_pragmas = runpy.run_path(str(QUALITY / "check-analyzer-policy.py"))["check_pragmas"]
receipt_checks = runpy.run_path(str(QUALITY / "receipts/check-test-results.py"))
verify_receipts = receipt_checks["verify_receipts"]
verify_isolated_receipts = receipt_checks["verify_isolated_receipts"]
expected_scenarios = receipt_checks["expected_scenarios"]

with patch.object(sys, "path", [str(QUALITY.parent / "refs"), *sys.path]):
    fetcher = importlib.import_module("fetch-ci-snapshot")

ASSET_URL = "https://api.github.com/repos/example/refs/releases/assets/123"
SIGNED_URL = "https://objects.githubusercontent.com/download?signature=example"


class SnapshotRequestTests(unittest.TestCase):
    def test_signed_url_without_token_needs_no_extra_headers(self):
        with patch.dict(os.environ, clear=True):
            request = fetcher.snapshot_request(SIGNED_URL)
        self.assertEqual(request.full_url, SIGNED_URL)
        self.assertEqual(request.header_items(), [])

    def test_github_asset_requests_binary_without_a_token(self):
        with patch.dict(os.environ, {"SHIPPING_REFS_TOKEN": " "}):
            request = fetcher.snapshot_request(ASSET_URL)
        self.assertEqual(request.header_items(), [("Accept", "application/octet-stream")])


class SnapshotRedirectTests(unittest.TestCase):
    def setUp(self):
        with patch.dict(os.environ, {"SHIPPING_REFS_TOKEN": " example-token "}):
            self.request = fetcher.snapshot_request(ASSET_URL)
        self.handler = fetcher.HTTPSRedirectHandler()

    def redirect_to(self, url):
        return self.handler.redirect_request(self.request, None, 302, "Found", {}, url)

    def test_same_host_redirect_preserves_github_headers(self):
        redirect = self.redirect_to(ASSET_URL + "?download=1")
        self.assertEqual(redirect.get_header("Authorization"), "Bearer example-token")
        self.assertEqual(redirect.get_header("Accept"), "application/octet-stream")
        self.assertEqual(redirect.get_header("X-github-api-version"), "2022-11-28")
        self.assertEqual(redirect.get_header("User-agent"), "DSMods-CI")

    def test_cross_host_redirect_omits_authorization_and_accept(self):
        redirect = self.redirect_to(SIGNED_URL)
        self.assertEqual(redirect.full_url, SIGNED_URL)
        self.assertFalse(redirect.has_header("Authorization"))
        self.assertFalse(redirect.has_header("Accept"))

    def test_redirect_to_http_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "snapshot redirect must use HTTPS"):
            self.redirect_to(ASSET_URL.replace("https:", "http:", 1))


class SnapshotReadTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name) / "assembly.dll"
        self.data = b"line\r\n\x1aend"
        self.path.write_bytes(self.data)
        original = self.path.lstat()
        self.fields = {
            key: getattr(original, key)
            for key in ("st_dev", "st_ino", "st_mode", "st_nlink", "st_size", "st_mtime_ns")
        }
        self.fields.update(st_birthtime_ns=10, st_file_attributes=0)

    def read(self, final_change_time):
        by_path = SimpleNamespace(**self.fields, st_ctime_ns=10)
        opened = SimpleNamespace(**self.fields, st_ctime_ns=20)
        after = SimpleNamespace(**self.fields, st_ctime_ns=final_change_time)
        with patch.object(Path, "lstat", return_value=by_path), patch.object(os, "fstat", side_effect=[opened, after]):
            return fetcher.refs.read_regular(self.path)

    def test_windows_path_and_handle_report_different_ctimes(self):
        self.assertEqual(self.read(20), self.data)

    def test_windows_handle_change_during_read_is_rejected(self):
        with self.assertRaisesRegex(ValueError, "file changed while reading"):
            self.read(30)


class PragmaTests(unittest.TestCase):
    def test_whitespace_after_marker_cannot_bypass_disable_policy(self):
        self.assertEqual([
            (1, "document the exact ABI or compatibility requirement above the pragma"),
            (1, "unbounded disable for CS0168"),
        ], list(check_pragmas(["# \tpragma warning disable CS0168"])))

    def test_whitespace_after_marker_cannot_bypass_restore_policy(self):
        self.assertEqual([
            (1, "duplicate diagnostic IDs in pragma"),
            (2, "restore without a matching disable for CS0168"),
        ], list(check_pragmas([
            "# pragma warning restore CS0168, CS0168",
            "#\tpragma warning restore CS0168",
        ])))

    def test_malformed_tokens_cannot_be_ignored(self):
        for token in ("FOO", "", "CA1031+CA1062", "CA1031/CA1062", "CA1031 CA1062"):
            with self.subTest(token=token):
                issues = list(check_pragmas(iter([
                    "// Reason: Needed by the external ABI.",
                    f"#pragma warning disable CA1031, {token}",
                    "#pragma warning restore CA1031",
                ])))
                self.assertIn((2, "specify individual diagnostic IDs in each pragma"), issues)

    def test_duplicate_ids_are_rejected_on_disable_and_restore(self):
        issues = list(check_pragmas([
            "// Reason: Needed by the external ABI.",
            "#pragma warning disable CA1031, CA1031",
            "#pragma warning restore CA1031, CA1031",
        ]))
        self.assertEqual([
            (2, "duplicate diagnostic IDs in pragma"),
            (3, "duplicate diagnostic IDs in pragma"),
        ], issues)

    def test_valid_tokens_and_trailing_line_comment(self):
        issues = list(check_pragmas([
            "// Reason: Needed by the external ABI.",
            "#pragma warning disable CA1031, 0168 // Managed interop.",
            "#pragma warning restore 0168, CA1031",
        ]))
        self.assertEqual([], issues)


class ReceiptTests(unittest.TestCase):
    @staticmethod
    def make_receipt(*outcomes):
        total = len(outcomes)
        definitions = "\n".join(
            f'<UnitTest id="{test_id}" name="{name}" storage="scenario.dll"/>'
            for test_id, _, name in outcomes
        )
        results = "\n".join(
            f'<UnitTestResult testId="{test_id}" executionId="{run_id}" testName="{name}" outcome="Passed"/>'
            for test_id, run_id, name in outcomes
        )
        return f"""<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <TestDefinitions>{definitions}</TestDefinitions>
  <Results>{results}</Results>
  <ResultSummary><Counters total="{total}" executed="{total}" passed="{total}"/></ResultSummary>
</TestRun>"""

    def verify(self, *outcomes):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "scenario.trx").write_text(self.make_receipt(*outcomes), encoding="utf-8")
            return verify_receipts(root, {"scenario.dll": ["ProviderBefore", "ProviderAfter"]})

    def test_locked_orders_require_one_fresh_receipt_per_scenario(self):
        only = ("test-1", "run-1", "ProviderBefore")
        after = ("test-2", "run-2", "ProviderAfter")
        expected = {"scenario.dll": ["ProviderBefore", "ProviderAfter"]}
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            first, second = root / "before.trx", root / "after.trx"
            first.write_text(self.make_receipt(only, after), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "one isolated result"):
                verify_isolated_receipts(root, expected)
            first.write_text(self.make_receipt(only), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "missing mandatory scenarios"):
                verify_isolated_receipts(root, expected)
            second.write_text(self.make_receipt(("test-2", "run-1", "ProviderAfter")), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "duplicate executionId"):
                verify_isolated_receipts(root, expected)
            second.write_text(self.make_receipt(after), encoding="utf-8")
            self.assertEqual({"scenario.dll": 2}, verify_isolated_receipts(root, expected))

    def test_filtered_all_pass_receipt_does_not_qualify(self):
        with self.assertRaisesRegex(ValueError, "missing mandatory scenarios.*ProviderAfter"):
            self.verify(("test-1", "run-1", "ProviderBefore"))

    def test_duplicate_outcomes_with_separate_ids_do_not_qualify(self):
        with self.assertRaisesRegex(ValueError, "duplicate mandatory outcomes.*ProviderAfter"):
            self.verify(
                ("test-1", "run-1", "ProviderBefore"),
                ("test-2", "run-2", "ProviderAfter"),
                ("test-3", "run-3", "ProviderAfter"),
            )

    def test_duplicate_execution_ids_do_not_qualify(self):
        with self.assertRaisesRegex(ValueError, "duplicate executionId"):
            self.verify(
                ("test-1", "run-1", "ProviderBefore"),
                ("test-2", "run-1", "ProviderAfter"),
            )

    def test_both_mandatory_cases_qualify(self):
        self.assertEqual({"scenario.dll": 2}, self.verify(
            ("test-1", "run-1", "ProviderBefore"),
            ("test-2", "run-2", "ProviderAfter"),
        ))

    def test_checkout_and_sale_omissions_fail_even_with_three_other_passing_results(self):
        assembly = "dojinshishop.zeroday.integrationtests.dll"
        required = {
            "BlockedBasketLeavesBothGoodsAndReceiptUntouched",
            "PartialBasketLeavesBothGoodsAndReceiptUntouched",
            "ProviderSingleClosesOnThirdSameDaySaleAndKeepsIndependentOverrides",
        }
        expected = [name for name in expected_scenarios("full")[assembly] if name.rsplit(".", 1)[-1] in required]
        self.assertEqual(required, {name.rsplit(".", 1)[-1] for name in expected})
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            outcomes = [(f"test-{index}", f"run-{index}", f"DifferentScenario{index}") for index in range(3)]
            (root / "subset.trx").write_text(self.make_receipt(*outcomes).replace("scenario.dll", assembly), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "missing mandatory scenarios"):
                verify_receipts(root, {assembly: expected})


if __name__ == "__main__":
    unittest.main()
