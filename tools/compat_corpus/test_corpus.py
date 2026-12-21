import struct
import tempfile
import unittest
from pathlib import Path

from command_audit import load_results, load_reviewed_cases
from run_corpus import compare_bmps, discover_corpus, load_bmp_rgb, runtime_failed, slugify
from scpcb_soak import completed_event_sequence, replace_once


def bmp(pixel: bytes) -> bytes:
    header = bytearray(54)
    struct.pack_into("<2sIHHIIiiHHII", header, 0, b"BM", 58, 0, 0, 54, 40, 1, 1, 1, 24, 0, 4)
    return bytes(header) + pixel + b"\0"


class CorpusTests(unittest.TestCase):
    def test_include_after_separator_and_ignore_false_positives(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "samples"
            samples.mkdir()
            (samples / "main.bb").write_text(
                'Print "x: Include ignored": Include "sub.bb"\n; Include "demo.bb"\n',
                encoding="ascii",
            )
            (samples / "sub.bb").write_text("Function Example()\nEnd Function", encoding="ascii")
            (samples / "demo.bb").write_text("Print 42", encoding="ascii")
            (samples / "readme.bb").write_text("; documentation", encoding="ascii")
            self.assertEqual(
                {item["rel"]: item["kind"] for item in discover_corpus(root)},
                {
                    "samples/demo.bb": "entrypoint", "samples/main.bb": "entrypoint",
                    "samples/readme.bb": "documentation", "samples/sub.bb": "include_only",
                },
            )

    def test_bitmap_comparison_rejects_truncated_pixels(self):
        with tempfile.TemporaryDirectory() as temp:
            red = Path(temp) / "red.bmp"
            green = Path(temp) / "green.bmp"
            red.write_bytes(bmp(b"\0\0\xff"))
            green.write_bytes(bmp(b"\0\xff\0"))
            self.assertEqual(load_bmp_rgb(red), (1, 1, b"\xff\0\0"))
            diff = compare_bmps(red, green)
            self.assertEqual(diff["mae"], 170)
            self.assertEqual(diff["pctDiffGt16"], 100)
            green.write_bytes(green.read_bytes()[:-1])
            self.assertFalse(compare_bmps(red, green)["compared"])

    def test_output_paths_distinguish_same_stem_and_punctuation(self):
        self.assertNotEqual(slugify("samples/a-b/main.bb"), slugify("samples/a_b/main.bb"))
        self.assertNotEqual(slugify("samples/a b.bb"), slugify("samples/a_b.bb"))

    def test_soak_patch_preserves_basic_field_separator_and_rejects_ambiguous_source(self):
        self.assertEqual(replace_once("match", r"(match)", r"\g<1> r\name"), r"match r\name")
        for source in ("", "match\nmatch"):
            with self.assertRaises(ValueError):
                replace_once(source, r"^match$", "replacement")

    def test_soak_requires_each_nonempty_save_to_be_loaded_from_the_menu(self):
        events = ["startup", "initial-load-complete", "menu", "new",
                  "saved|123", "menu", "loaded|1", "saved|124", "menu", "loaded|2"]
        self.assertTrue(completed_event_sequence(events, 2))
        self.assertFalse(completed_event_sequence(events[:-1], 2))
        for index, invalid in ((4, "saved|0"), (5, "new"), (9, "loaded|1")):
            broken = events.copy()
            broken[index] = invalid
            self.assertFalse(completed_event_sequence(broken, 2))

    def test_runtime_reports_unhandled_exception_before_windows_finishes_reporting(self):
        observation = {"exitCode": None, "capture": {"reason": "no_visible_window"}, "stderr": ""}
        self.assertFalse(runtime_failed(observation))
        observation["stderr"] = "Unhandled exception. Graphics unavailable"
        self.assertTrue(runtime_failed(observation))

    def test_reviewed_cases_require_passing_trx_results(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp)
            trx = path / "result.trx"
            trx.write_text("""<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <TestDefinitions>
                <UnitTest id="a"><TestMethod className="Suite" name="Case"/></UnitTest>
                <UnitTest id="b"><TestMethod className="Suite" name="Case"/></UnitTest>
                <UnitTest id="c"><TestMethod className="Suite" name="Pass"/></UnitTest>
              </TestDefinitions><Results>
                <UnitTestResult testId="a" outcome="Passed"/>
                <UnitTestResult testId="b" outcome="NotExecuted"/>
                <UnitTestResult testId="c" outcome="Passed"/>
              </Results></TestRun>""", encoding="utf-8")
            manifest = path / "cases.tsv"
            manifest.write_text("test\tcommands\tassertion\nSuite.Case\tSin Cos\tdegrees\n"
                                "Suite.Pass\tAsc\tunsigned byte\nSuite.Missing\tMid\tone-based offset\n",
                                encoding="utf-8")
            evidence = load_reviewed_cases(manifest, load_results([trx]))
            self.assertFalse(evidence["sin"][0]["passed"])
            self.assertFalse(evidence["cos"][0]["passed"])
            self.assertTrue(evidence["asc"][0]["passed"])
            self.assertFalse(evidence["mid"][0]["passed"])


if __name__ == "__main__":
    unittest.main()
