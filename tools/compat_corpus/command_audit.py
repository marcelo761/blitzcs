#!/usr/bin/env python3
"""Audit all 534 historical Blitz3D commands for suspected stubs and candidate behavioral tests.

Reads:
  - profiles/blitz3d.json (the 534 historical registrations)
  - artifacts/windows-runtime-catalog/Win64.json (current managed bindings)
  - src/**/*.cs (locates bound method bodies to flag potential stubs/no-ops)
  - tests/**/*.cs, tests/**/*.bb (finds mentions for the command-to-test matrix)

Writes:
  - JSON report (--json)
  - Markdown matrix (--markdown)
"""

from __future__ import annotations

import argparse
import csv
import json
import re
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parents[2]
REVIEWED_CASES = Path(__file__).with_name("command_cases.tsv")
SKIP_DIRS = {"bin", "obj", ".git", "artifacts", "node_modules"}
SKIP_TEST_PROJECTS = {
    "BlitzCS.BinaryCompiler.Tests",
    "BlitzCS.BinaryCompiler.Unpack.Tests",
    "BlitzCS.BinaryCompiler.Win32.Tests",
    "BlitzCS.OriginalRuntime.Host.Tests",
}

METHOD_DECL_RE = re.compile(
    r"^[ \t]*(?:public|internal|private|protected)?[ \t]+(?:static[ \t]+)?(?:unsafe[ \t]+)?(?:async[ \t]+)?"
    r"(?:[\w<>\[\].,\?]+[ \t]+)+([A-Za-z_]\w*)[ \t]*\(([^)]*)\)",
    re.MULTILINE,
)
NAMESPACE_RE = re.compile(r"^\s*namespace\s+([A-Za-z0-9_.]+)\s*[;{]", re.MULTILINE)
CS_TEST_ATTR_RE = re.compile(
    r"\[(?:Fact|Theory|WindowsSmokeFact|CanvasSmokeFact|SmokeFact|VulkanSmokeFact|"
    r"D3D11SmokeFact|NativeSmokeFact|AudioSmokeFact|WindowSmokeFact|SkippableFact|"
    r"InlineData|[A-Za-z0-9_]*Fact|[A-Za-z0-9_]*Theory)[^\]]*\]"
)
CS_METHOD_SIG_RE = re.compile(
    r"(?:public|private|internal|protected)\s+(?:static\s+)?(?:async\s+)?[\w<>\[\].,\?]+\s+([A-Za-z_]\w*)\s*\("
)
ASSERT_RE = re.compile(r"\bAssert\s*\.")
COMMENT_LINE_RE = re.compile(r"//[^\n]*")
BLOCK_COMMENT_RE = re.compile(r"/\*.*?\*/", re.DOTALL)


def strip_cs_comments(text: str) -> str:
    text = BLOCK_COMMENT_RE.sub("", text)
    return COMMENT_LINE_RE.sub("", text)


def extract_brace_body(text: str, open_idx: int) -> str:
    depth = 0
    i = open_idx
    n = len(text)
    in_str = False
    in_char = False
    in_line_comment = False
    in_block_comment = False
    while i < n:
        ch = text[i]
        nxt = text[i + 1] if i + 1 < n else ""
        if in_line_comment:
            if ch == "\n":
                in_line_comment = False
        elif in_block_comment:
            if ch == "*" and nxt == "/":
                in_block_comment = False
                i += 1
        elif in_str:
            if ch == "\\":
                i += 1
            elif ch == '"':
                in_str = False
        elif in_char:
            if ch == "\\":
                i += 1
            elif ch == "'":
                in_char = False
        else:
            if ch == "/" and nxt == "/":
                in_line_comment = True
                i += 1
            elif ch == "/" and nxt == "*":
                in_block_comment = True
                i += 1
            elif ch == '"':
                in_str = True
            elif ch == "'":
                in_char = True
            elif ch == "{":
                depth += 1
            elif ch == "}":
                depth -= 1
                if depth == 0:
                    return text[open_idx : i + 1]
        i += 1
    return text[open_idx:]


def extract_expr_body(text: str, arrow_idx: int) -> str:
    end = text.find(";", arrow_idx)
    return text[arrow_idx : end + 1] if end != -1 else text[arrow_idx : arrow_idx + 200]


def index_source_methods(src_root: Path) -> dict[tuple[str, str], list[dict[str, Any]]]:
    """Map (FullTypeName, MethodName) -> list of {file, line, body, params}."""
    index: dict[tuple[str, str], list[dict[str, Any]]] = defaultdict(list)
    for cs_file in sorted(src_root.rglob("*.cs")):
        if any(part in SKIP_DIRS for part in cs_file.parts):
            continue
        try:
            content = cs_file.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        ns_match = NAMESPACE_RE.search(content)
        ns = ns_match.group(1) if ns_match else ""
        # Match top-level (non-indented) class declarations to avoid nested private helper classes.
        top_class_re = re.compile(
            r"^(?:public|internal|static|partial|sealed|abstract| )*\bclass[ \t]+([A-Za-z_]\w*)",
            re.MULTILINE,
        )
        classes = list(top_class_re.finditer(content))
        if not classes:
            continue
        # Map position -> active class name (simple nested-agnostic heuristic: nearest preceding class decl).
        for m in METHOD_DECL_RE.finditer(content):
            pos = m.start()
            method_name = m.group(1)
            if method_name in {"if", "for", "foreach", "while", "switch", "using", "lock", "catch", "return", "new"}:
                continue
            cls_name = None
            for cm in classes:
                if cm.start() < pos:
                    cls_name = cm.group(1)
                else:
                    break
            if not cls_name:
                continue
            # Also track full name and simple name.
            full_type = f"{ns}.{cls_name}" if ns else cls_name
            line_no = content.count("\n", 0, pos) + 1
            tail_start = m.end() - 2
            sig_end = content[max(0, tail_start) : m.end() + 4]
            if "=>" in sig_end:
                arrow = content.find("=>", m.start())
                body = extract_expr_body(content, arrow)
            elif "{" in sig_end:
                brace = content.find("{", m.start())
                body = extract_brace_body(content, brace)
            else:
                # Could be newline before '{' or expression.
                nxt_brace = content.find("{", m.end())
                nxt_semi = content.find(";", m.end())
                nxt_arrow = content.find("=>", m.end())
                candidates = [(p, k) for p, k in ((nxt_brace, "{"), (nxt_arrow, "=>")) if p != -1 and p - m.end() < 80]
                if nxt_semi != -1 and (not candidates or nxt_semi < min(p for p, _ in candidates)):
                    continue
                if not candidates:
                    continue
                first_pos, kind = min(candidates)
                if kind == "{":
                    body = extract_brace_body(content, first_pos)
                else:
                    body = extract_expr_body(content, first_pos)
            rel = cs_file.relative_to(REPO_ROOT).as_posix()
            entry = {
                "file": rel,
                "line": line_no,
                "params": m.group(2).strip(),
                "body": body,
            }
            index[(full_type, method_name)].append(entry)
    return index


def classify_body(body: str, return_type: str | None) -> tuple[str, str]:
    clean = strip_cs_comments(body).strip()
    if clean.startswith("{") and clean.endswith("}"):
        inner = clean[1:-1].strip()
    elif clean.startswith("=>"):
        inner = clean[2:].rstrip(";").strip()
    else:
        inner = clean

    if "NotImplementedException" in inner:
        return "stub_not_implemented", "throws NotImplementedException"
    if not inner:
        return "stub_empty", "empty body"
    # Statements split by ';'
    stmts = [s.strip() for s in inner.split(";") if s.strip()]
    # Only discard assignments like `_ = x;` or `CheckThreadIfStarted()` / `RequireRenderer()`
    trivial_guard_re = re.compile(
        r"^(?:_\s*=\s*[\w().,\s]+|CheckThreadIfStarted\(\)|CheckThread\(\)|RequireRenderer\(\)|RequireWindow\(\)|EnsureInitialized\(\)|EnsureInit\(\))$"
    )
    if stmts and all(trivial_guard_re.match(s) for s in stmts):
        return "noop_guards_only", "only guard/discard statements"
    if re.fullmatch(r"return\s+(?:0|0f|0\.0f?|\"\"|false|true|null|-1|1|\d+)\s*", stmts[-1]) and all(
        trivial_guard_re.match(s) for s in stmts[:-1]
    ):
        return "stub_constant_return", f"returns constant ({stmts[-1]})"
    if return_type is not None and re.fullmatch(r"(?:0|0f|0\.0f?|\"\"|false|true|null|-1|1|\d+)", inner):
        return "stub_constant_return", f"returns constant (=> {inner})"
    if "NotSupportedException" in inner and len(stmts) <= 2:
        return "unsupported_throw", "throws NotSupportedException"
    return "no_direct_stub_detected", f"{len(stmts)} stmt(s)"


def collect_cs_tests(tests_root: Path) -> list[dict[str, Any]]:
    tests: list[dict[str, Any]] = []
    for cs_file in sorted(tests_root.rglob("*.cs")):
        if any(part in SKIP_DIRS or part in SKIP_TEST_PROJECTS for part in cs_file.parts):
            continue
        try:
            content = cs_file.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        rel = cs_file.relative_to(REPO_ROOT).as_posix()
        attr_matches = list(CS_TEST_ATTR_RE.finditer(content))
        if not attr_matches:
            continue
        using_static = bool(re.search(r"^\s*using\s+static\s+Blitz", content, re.MULTILINE))
        for am in attr_matches:
            sig = CS_METHOD_SIG_RE.search(content, am.end())
            if not sig or sig.start() - am.end() > 400:
                continue
            test_name = sig.group(1)
            brace = content.find("{", sig.end())
            if brace == -1 or brace - sig.end() > 200:
                continue
            body = extract_brace_body(content, brace)
            line_no = content.count("\n", 0, sig.start()) + 1
            clean = strip_cs_comments(body)
            has_assert = bool(ASSERT_RE.search(clean))
            tests.append(
                {
                    "file": rel,
                    "line": line_no,
                    "name": test_name,
                    "body": clean,
                    "has_assert": has_assert,
                    "using_static": using_static,
                }
            )
    return tests


def collect_bb_fixtures(tests_root: Path) -> list[dict[str, Any]]:
    fixtures: list[dict[str, Any]] = []
    for bb_file in sorted(tests_root.rglob("*.bb")):
        if any(part in SKIP_DIRS or part in SKIP_TEST_PROJECTS for part in bb_file.parts):
            continue
        try:
            content = bb_file.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        # Strip ; comments
        lines = [line.split(";", 1)[0] for line in content.splitlines()]
        clean = "\n".join(lines)
        # Strip string literals so command names inside strings don't count.
        clean = re.sub(r'"[^"]*"', '""', clean)
        fixtures.append(
            {
                "file": bb_file.relative_to(REPO_ROOT).as_posix(),
                "body": clean,
            }
        )
    return fixtures


def load_results(paths: list[Path]) -> dict[str, list[str]]:
    outcomes: dict[str, list[str]] = defaultdict(list)
    for path in paths:
        root = ET.parse(path).getroot()
        test_names = {}
        for test in root.findall(".//{*}UnitTest"):
            method = test.find("{*}TestMethod")
            if method is not None:
                test_names[test.attrib["id"]] = f'{method.attrib["className"]}.{method.attrib["name"]}'
        for result in root.findall(".//{*}UnitTestResult"):
            if test_name := test_names.get(result.attrib["testId"]):
                outcomes[test_name].append(result.attrib["outcome"])
    return outcomes


def load_reviewed_cases(path: Path, outcomes: dict[str, list[str]]) -> dict[str, list[dict[str, Any]]]:
    evidence: dict[str, list[dict[str, Any]]] = defaultdict(list)
    with path.open(encoding="utf-8", newline="") as manifest:
        for row in csv.DictReader(manifest, delimiter="\t"):
            results = outcomes.get(row["test"], [])
            measurement = {
                "test": row["test"],
                "assertion": row["assertion"],
                "outcomes": results,
                "passed": bool(results) and all(result == "Passed" for result in results),
            }
            for command in row["commands"].split():
                evidence[command.casefold()].append(measurement)
    return evidence


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--profile", type=Path, default=REPO_ROOT / "profiles" / "blitz3d.json")
    parser.add_argument("--catalog", type=Path, default=REPO_ROOT / "artifacts" / "windows-runtime-catalog" / "Win64.json")
    parser.add_argument("--json", type=Path, default=None)
    parser.add_argument("--markdown", type=Path, default=None)
    parser.add_argument("--trx", type=Path, action="append", default=[], help="Test result file for reviewed assertions")
    args = parser.parse_args()

    profile = json.loads(args.profile.read_text(encoding="utf-8"))
    catalog = json.loads(args.catalog.read_text(encoding="utf-8"))
    cat_by_name = {f["name"].casefold(): f for f in catalog["functions"]}
    reviewed = load_reviewed_cases(REVIEWED_CASES, load_results(args.trx))
    if unknown := reviewed.keys() - {entry["name"].casefold() for entry in profile["functions"]}:
        parser.error(f"Reviewed cases contain commands absent from the profile: {', '.join(sorted(unknown))}")

    print("Indexing src/ methods...")
    src_index = index_source_methods(REPO_ROOT / "src")
    print(f"  indexed {sum(len(v) for v in src_index.values())} methods across {len(src_index)} (type, name) keys")

    print("Collecting tests/**/*.cs and tests/**/*.bb...")
    cs_tests = collect_cs_tests(REPO_ROOT / "tests")
    bb_fixtures = collect_bb_fixtures(REPO_ROOT / "tests")
    print(f"  found {len(cs_tests)} C# test methods and {len(bb_fixtures)} .bb fixtures")

    # Pre-compile regexes per command? Better: tokenize identifiers in every test body!
    # In C#, look for `.MethodName(` or `MethodName(`
    test_method_tokens: list[tuple[dict[str, Any], set[str], set[str]]] = []
    dot_call_re = re.compile(r"\.\s*([A-Za-z_]\w*)\s*\(")
    any_call_re = re.compile(r"\b([A-Za-z_]\w*)\s*\(")
    for t in cs_tests:
        if not t["has_assert"]:
            continue
        dotted = {m.group(1).casefold() for m in dot_call_re.finditer(t["body"])}
        # Also catch `using static` or `LegacyGraphics.X` or quoted command string tests like `"X("`
        # Keep non-dotted calls only for checking if needed, distinguish via dotted match + BB fixtures.
        any_id = {m.group(1).casefold() for m in any_call_re.finditer(t["body"])}
        test_method_tokens.append((t, dotted, any_id))

    bb_tokens: list[tuple[dict[str, Any], set[str]]] = []
    bb_id_re = re.compile(r"\b([A-Za-z_]\w*)[%#$]?\b")
    for f in bb_fixtures:
        ids = {m.group(1).casefold() for m in bb_id_re.finditer(f["body"])}
        bb_tokens.append((f, ids))

    rows: list[dict[str, Any]] = []
    # Also scan non-test files (e.g. test helpers / embedded BB strings in C# tests)
    all_test_cs_text = []
    for cs_file in sorted((REPO_ROOT / "tests").rglob("*.cs")):
        if any(part in SKIP_DIRS or part in SKIP_TEST_PROJECTS for part in cs_file.parts):
            continue
        try:
            content = cs_file.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        all_test_cs_text.append((cs_file.relative_to(REPO_ROOT).as_posix(), content))

    # Pre-index word tokens per test file for fast indirect-ref lookup.
    file_word_sets: list[tuple[str, set[str]]] = []
    word_re = re.compile(r"\b([A-Za-z_]\w*)\b")
    for rel, content in all_test_cs_text:
        file_word_sets.append((rel, {m.group(1).casefold() for m in word_re.finditer(content)}))

    for entry in sorted(profile["functions"], key=lambda e: e["name"].casefold()):
        name = entry["name"]
        key = name.casefold()
        module = Path(entry["contract"]["source"].split(":")[0]).stem
        binding = cat_by_name.get(key)
        ret = entry.get("returnType")

        source_loc = None
        body_status = "unbound"
        body_note = "not in catalog"
        bound_type = None
        bound_method = None
        if binding:
            bound_type = binding["type"]
            bound_method = binding["method"]
            candidates = src_index.get((bound_type, bound_method), [])
            if candidates:
                # Prefer overload whose param count matches
                expected_argc = len(entry.get("parameters", []))
                best = candidates[0]
                for c in candidates:
                    c_argc = 0 if not c["params"] else c["params"].count(",") + 1
                    if c_argc == expected_argc:
                        best = c
                        break
                source_loc = f"{best['file']}:{best['line']}"
                body_status, body_note = classify_body(best["body"], ret)
            else:
                body_status = "source_not_found"
                body_note = f"{bound_type}.{bound_method}"

        # Match exact bound method declaration too, even if class nesting differs.
        method_key = (bound_method or name).casefold()
        cs_hits = []
        for t, dotted, any_id in test_method_tokens:
            if key in dotted or method_key in dotted:
                cs_hits.append(f"{t['file']}:{t['line']}::{t['name']}")
            elif t.get("using_static") and (key in any_id or method_key in any_id):
                cs_hits.append(f"{t['file']}:{t['line']}::{t['name']}")
        # Match BB fixtures on exact command word (exclude pure comments/strings done above)
        bb_hits = [f["file"] for f, ids in bb_tokens if key in ids]
        helper_hits = []
        if not cs_hits and not bb_hits:
            for rel, wset in file_word_sets:
                if (key in wset or method_key in wset) and ("Tests.cs" in rel or "Test" in rel):
                    helper_hits.append(rel)

        verified_cases = reviewed.get(key, [])
        test_status = "verified_behavior" if any(case["passed"] for case in verified_cases) else (
            "reviewed_unverified" if verified_cases else
            "candidate_cs" if cs_hits else "candidate_bb" if bb_hits else "indirect_ref" if helper_hits else "uncovered"
        )

        rows.append(
            {
                "name": name,
                "module": module,
                "returnType": ret,
                "parameters": entry.get("parameters", []),
                "boundType": bound_type,
                "boundMethod": bound_method,
                "source": source_loc,
                "bodyStatus": body_status,
                "bodyNote": body_note,
                "testStatus": test_status,
                "reviewedTests": verified_cases,
                "csTests": cs_hits[:5],
                "csTestCount": len(cs_hits),
                "bbFixtures": bb_hits[:5],
                "bbFixtureCount": len(bb_hits),
                "helperRefs": helper_hits[:3],
            }
        )

    # Summaries
    body_counts: dict[str, int] = defaultdict(int)
    test_counts: dict[str, int] = defaultdict(int)
    for r in rows:
        body_counts[r["bodyStatus"]] += 1
        test_counts[r["testStatus"]] += 1

    flagged = [r for r in rows if r["bodyStatus"] != "no_direct_stub_detected"]
    unverified = [r for r in rows if r["testStatus"] != "verified_behavior"]

    report = {
        "total": len(rows),
        "bodyStatusCounts": dict(sorted(body_counts.items())),
        "testStatusCounts": dict(sorted(test_counts.items())),
        "flaggedBodies": flagged,
        "unverifiedBehaviorCount": len(unverified),
        "commands": rows,
    }

    print("\n=== BODY AUDIT SUMMARY (534 historical commands) ===")
    for k, v in sorted(body_counts.items()):
        print(f"  {k:<24} {v}")
    if flagged:
        print("\nFlagged bodies:")
        for r in flagged:
            print(f"  {r['name']:<26} {r['bodyStatus']:<22} {r['source'] or '-'}  ({r['bodyNote']})")

    print("\n=== TEST REFERENCE SUMMARY (534 historical commands) ===")
    for k, v in sorted(test_counts.items()):
        print(f"  {k:<24} {v}")
    strict_uncovered = [r for r in rows if r["testStatus"] == "uncovered"]
    indirect_only = [r for r in rows if r["testStatus"] == "indirect_ref"]
    print(f"\nUncovered ({len(strict_uncovered)}):")
    if strict_uncovered:
        by_mod: dict[str, list[str]] = defaultdict(list)
        for r in strict_uncovered:
            by_mod[r["module"]].append(r["name"])
        for mod, names in sorted(by_mod.items()):
            print(f"  [{mod}] ({len(names)}): {', '.join(names)}")
    if indirect_only:
        print(f"\nIndirect text-ref only ({len(indirect_only)}):")
        by_mod = defaultdict(list)
        for r in indirect_only:
            by_mod[r["module"]].append(r["name"])
        for mod, names in sorted(by_mod.items()):
            print(f"  [{mod}] ({len(names)}): {', '.join(names)}")

    if args.json:
        args.json.parent.mkdir(parents=True, exist_ok=True)
        args.json.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        print(f"\nWrote JSON: {args.json}")

    if args.markdown:
        lines = [
            "# Historical Blitz3D Command Audit & Test Matrix (534 commands)",
            "",
            f"Generated by `python tools/compat_corpus/command_audit.py` against `{args.catalog.name}`.",
            "",
            "Verified behavior requires a reviewed assertion and a passing test result. Candidate references and body analysis are heuristic.",
            "",
            "## Body Status Summary",
            "",
            "| Status | Count |",
            "| --- | ---: |",
        ]
        for k, v in sorted(body_counts.items()):
            lines.append(f"| `{k}` | {v} |")
        lines += [
            "",
            "## Test Reference Summary",
            "",
            "| Status | Count |",
            "| --- | ---: |",
        ]
        for k, v in sorted(test_counts.items()):
            lines.append(f"| `{k}` | {v} |")
        lines += [
            "",
            "## Matrix",
            "",
            "| Command | Module | Binding | Body | Test status | Test reference |",
            "| --- | --- | --- | --- | --- | --- |",
        ]
        for r in rows:
            evidence = r["csTests"][0] if r["csTests"] else (
                r["bbFixtures"][0] if r["bbFixtures"] else (r["helperRefs"][0] if r["helperRefs"] else "—")
            )
            if r["reviewedTests"]:
                case = next((case for case in r["reviewedTests"] if case["passed"]), r["reviewedTests"][0])
                evidence = f'{case["test"]} ({case["assertion"]})'
            loc = f"`{r['source']}`" if r["source"] else "—"
            lines.append(
                f"| `{r['name']}` | `{r['module']}` | {loc} | `{r['bodyStatus']}` ({r['bodyNote']}) | `{r['testStatus']}` | `{evidence}` |"
            )
        args.markdown.parent.mkdir(parents=True, exist_ok=True)
        args.markdown.write_text("\n".join(lines) + "\n", encoding="utf-8")
        print(f"Wrote Markdown: {args.markdown}")

    return 1 if flagged or unverified else 0


if __name__ == "__main__":
    raise SystemExit(main())
