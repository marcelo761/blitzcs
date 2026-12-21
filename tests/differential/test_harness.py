"""Unit tests for differential harness mechanics; fake data is not original output."""

import json
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

from tools.differential import compare_capture, load_manifest, main, normalize_newlines, run_harness


class HarnessTests(unittest.TestCase):
    def test_normalizes_only_newline_style(self):
        self.assertEqual("a\nb\n", normalize_newlines("a\r\nb\r"))
        self.assertEqual(" a\n", normalize_newlines(" a\n"))

    def test_compares_phase_success_semantics_and_stdout(self):
        actual = {"phase": "run", "stdout": "ok\n", "exit_code": 0}
        self.assertEqual("match", compare_capture(actual, actual)[0])
        self.assertEqual(
            "mismatch",
            compare_capture(actual, {"phase": "run", "stdout": "different", "exit_code": 0})[0],
        )
        self.assertEqual(
            "mismatch",
            compare_capture(
                {"phase": "runtime_error", "stdout": "partial A", "exit_code": 7},
                {"phase": "runtime_error", "stdout": "", "exit_code": 2},
            )[0],
        )
        self.assertEqual(
            "match",
            compare_capture(
                {"phase": "compile_error", "stdout": "diagnostic A", "exit_code": 1},
                {"phase": "compile_error", "stdout": "diagnostic B", "exit_code": 2},
            )[0],
        )

    def test_no_original_is_pending_and_local_expectations_still_run(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "fixtures" / "hello.bb"
            source.parent.mkdir()
            source.write_text("Print 1\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({"fixtures": [{
                "name": "hello", "source": "fixtures/hello.bb",
                "expected_phase": "run", "expected_stdout": "hello\n",
            }]}), encoding="utf-8")
            calls = [Mock(returncode=0, stdout="", stderr=""),
                     Mock(returncode=0, stdout="hello\n", stderr="")]
            runner = Mock(side_effect=calls)
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json", runner=runner)
            self.assertEqual("pass", report["fixtures"][0]["local_status"])
            self.assertEqual("pending", report["fixtures"][0]["comparison_status"])
            self.assertEqual(1, report["totals"]["comparison_pending"])
            self.assertFalse(any("original" in str(call.args) for call in runner.call_args_list))

    def test_malformed_original_adapter_is_adapter_error(self):
        self.assertEqual(
            "adapter_error",
            compare_capture({"phase": "run", "stdout": "x", "exit_code": 0}, "not json")[0],
        )
        self.assertEqual(
            "adapter_error",
            compare_capture({"phase": "run", "stdout": "x", "exit_code": 0},
                            {"phase": "run", "stdout": "x", "exit_code": True})[0],
        )
        self.assertEqual(
            "adapter_error",
            compare_capture({"phase": "run", "stdout": "x", "exit_code": 0},
                            {"phase": "run", "stdout": "x", "exit_code": 0, "stderr": ""})[0],
        )

    def test_manifest_rejects_duplicate_names_and_missing_sources(self):
        with tempfile.TemporaryDirectory() as temp:
            manifest = Path(temp) / "fixtures.json"
            item = {"name": "dupe", "source": "missing.bb", "expected_phase": "run"}
            manifest.write_text(json.dumps({"fixtures": [item, item]}), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "duplicate fixture name"):
                load_manifest(manifest)
            manifest.write_text(json.dumps({"fixtures": [item]}), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "does not exist"):
                run_harness("dotnet", "cli.dll", manifest, Path(temp) / "report.json",
                            runner=Mock())

    def test_original_timeout_is_adapter_error(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "hello.bb"
            source.write_text("Print 1\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({"fixtures": [{
                "name": "hello", "source": "hello.bb", "expected_phase": "run",
            }]}), encoding="utf-8")
            runner = Mock(side_effect=[
                Mock(returncode=0, stdout="", stderr=""),
                Mock(returncode=0, stdout="ok\n", stderr=""),
                subprocess.TimeoutExpired(["adapter"], 1),
            ])
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json",
                                 original_runner="adapter", timeout=1, runner=runner)
            self.assertEqual("adapter_error", report["fixtures"][0]["comparison_status"])

    def test_local_timeout_fails_even_when_runtime_error_is_expected(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "hello.bb").write_text("Print 1\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({"fixtures": [{
                "name": "hello", "source": "hello.bb", "expected_phase": "runtime_error",
            }]}), encoding="utf-8")
            runner = Mock(side_effect=[
                Mock(returncode=0, stdout="", stderr=""),
                subprocess.TimeoutExpired(["dotnet", "hello.dll"], 1),
            ])
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json",
                                 runner=runner)
            self.assertEqual("fail", report["fixtures"][0]["local_status"])
            self.assertTrue(report["fixtures"][0]["actual"]["timed_out"])

    def test_local_timeout_cannot_match_original_runtime_error(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "hello.bb").write_text("Print 1\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({"fixtures": [{
                "name": "hello", "source": "hello.bb", "expected_phase": "runtime_error",
            }]}), encoding="utf-8")
            runner = Mock(side_effect=[
                Mock(returncode=0, stdout="", stderr=""),
                subprocess.TimeoutExpired(["dotnet", "hello.dll"], 1),
                Mock(returncode=0, stdout=json.dumps({
                    "phase": "runtime_error", "stdout": "", "exit_code": 7,
                }), stderr=""),
            ])
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json",
                                 original_runner="adapter", timeout=1, runner=runner)
            self.assertEqual("mismatch", report["fixtures"][0]["comparison_status"])
            self.assertIn("local process timed out", report["fixtures"][0]["comparison_reason"])

    def test_require_original_fails_when_report_has_pending_comparisons(self):
        pending = {"totals": {"local_fail": 0, "comparison_mismatch": 0,
                              "comparison_adapter_error": 0, "comparison_pending": 1}}
        with patch("tools.differential.run_harness", return_value=pending), \
             patch("builtins.print"):
            self.assertEqual(1, main(["--require-original"]))

    def test_python_original_runner_is_invoked_with_current_interpreter(self):
        import sys
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "hello.bb"
            source.write_text("Print 1\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({"fixtures": [{
                "name": "hello", "source": "hello.bb", "expected_phase": "run",
                "expected_stdout": "1\n",
            }]}), encoding="utf-8")
            runner = Mock(side_effect=[
                Mock(returncode=0, stdout="", stderr=""),
                Mock(returncode=0, stdout="1\n", stderr=""),
                Mock(returncode=0, stdout=json.dumps({
                    "phase": "run", "stdout": "1\n", "exit_code": 0,
                }), stderr=""),
            ])
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json",
                                 original_runner="tools/adapter.py", timeout=1, runner=runner)
            self.assertEqual("match", report["fixtures"][0]["comparison_status"])
            self.assertEqual([sys.executable, "tools/adapter.py", str(source.resolve())],
                             runner.call_args_list[2].args[0])

    def test_runtime_error_marker_with_exit_zero_matches_original_runtime_error(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "oob.bb"
            source.write_text("Dim a(1)\nPrint a(2)\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({"fixtures": [{
                "name": "oob", "source": "oob.bb", "expected_phase": "runtime_error",
                "expected_stdout": "",
            }]}), encoding="utf-8")
            runner = Mock(side_effect=[
                Mock(returncode=0, stdout="", stderr=""),
                Mock(returncode=0, stdout=b"", stderr=b"Error!: Array index out of bounds\n"),
                Mock(returncode=0, stdout=json.dumps({
                    "phase": "runtime_error", "stdout": "", "exit_code": 0,
                }), stderr=""),
            ])
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json",
                                 original_runner="adapter", timeout=1, runner=runner)
            self.assertEqual("pass", report["fixtures"][0]["local_status"])
            self.assertEqual("runtime_error", report["fixtures"][0]["actual"]["phase"])
            self.assertEqual(0, report["fixtures"][0]["actual"]["exit_code"])
            self.assertEqual("match", report["fixtures"][0]["comparison_status"])
            self.assertEqual("0", runner.call_args_list[1].kwargs["env"]["BLITZCS_ERROR_DIALOG"])

    def test_cp1252_bytes_in_local_stdout_are_decoded_losslessly(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "euro.bb"
            source.write_text("Print Chr(128)\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({"fixtures": [{
                "name": "euro", "source": "euro.bb", "expected_phase": "run",
                "expected_stdout": "\u20ac\n",
            }]}), encoding="utf-8")
            runner = Mock(side_effect=[
                Mock(returncode=0, stdout="", stderr=""),
                Mock(returncode=0, stdout=b"\x80\r\n", stderr=b""),
                Mock(returncode=0, stdout=json.dumps({
                    "phase": "run", "stdout": "\u20ac\n", "exit_code": 0,
                }), stderr=""),
            ])
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json",
                                 original_runner="adapter", timeout=1, runner=runner)
            self.assertEqual("pass", report["fixtures"][0]["local_status"])
            self.assertEqual("match", report["fixtures"][0]["comparison_status"])

    def test_blitzcs_only_manifest_skips_original_and_passes_require_original(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "sdl.bb"
            source.write_text("Print 1\n", encoding="utf-8")
            manifest = root / "fixtures.json"
            manifest.write_text(json.dumps({
                "blitzcs_only": True,
                "blitzcs_only_reason": "no original equivalent",
                "fixtures": [{
                    "name": "sdl", "source": "sdl.bb", "expected_phase": "run",
                    "expected_stdout": "1\n",
                }],
            }), encoding="utf-8")
            runner = Mock(side_effect=[
                Mock(returncode=0, stdout="", stderr=""),
                Mock(returncode=0, stdout=b"1\n", stderr=b""),
            ])
            report = run_harness("dotnet", "cli.dll", manifest, root / "report.json",
                                 original_runner="adapter", require_original=True, timeout=1, runner=runner)
            self.assertEqual(2, runner.call_count)
            self.assertEqual("pass", report["fixtures"][0]["local_status"])
            self.assertEqual("skipped_blitzcs_only", report["fixtures"][0]["comparison_status"])
            self.assertEqual("no original equivalent", report["fixtures"][0]["comparison_reason"])
            self.assertEqual(1, report["totals"]["comparison_skipped"])
            self.assertEqual(0, report["totals"]["comparison_pending"])
            with patch("tools.differential.run_harness", return_value=report), patch("builtins.print"):
                self.assertEqual(0, main(["--require-original"]))


if __name__ == "__main__":
    unittest.main()
