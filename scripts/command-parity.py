"""Compare managed runtime bindings against the historical Blitz3D registrations."""
import argparse
import json
from pathlib import Path


def index(entries):
    result = {}
    for command in entries:
        key = command["name"].casefold()
        if key in result:
            raise ValueError(f"Ambiguous command {command['name']}")
        result[key] = command
    return result


def signature(entry):
    return {key: entry.get(key, [] if key == "defaults" else None)
            for key in ("parameters", "defaults", "returnType")}


def audit(profile, catalog):
    expected = index(profile["functions"])
    bindings = index(catalog["functions"])
    modules, missing, mismatches = {}, [], {}
    for key, entry in expected.items():
        module = Path(entry["contract"]["source"].split(":")[0]).stem
        totals = modules.setdefault(module, dict(total=0, bound=0, exact=0))
        totals["total"] += 1
        name = entry["name"]
        if key not in bindings:
            missing.append(name)
            continue
        totals["bound"] += 1
        original, actual = signature(entry), signature(bindings[key])
        if original != actual:
            mismatches[name] = {"expected": original, "actual": actual}
        else:
            totals["exact"] += 1
    return dict(reference=profile["metadata"]["sourceCommit"], total=len(expected),
                bound=len(expected) - len(missing), exact=len(expected) - len(missing) - len(mismatches),
                modules=modules, missing=sorted(missing), mismatches=mismatches,
                extra=sorted(bindings[k]["name"] for k in bindings.keys() - expected.keys()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--missing", type=Path)
    parser.add_argument("--strict", action="store_true", help="Require every historical signature")
    args = parser.parse_args()
    reference = Path(__file__).resolve().parents[1] / "profiles" / "blitz3d.json"
    result = audit(json.loads(reference.read_text()), json.loads(args.catalog.read_text()))
    if args.output:
        args.output.write_text(json.dumps(result, indent=2, sort_keys=True) + "\n")
    if args.missing:
        args.missing.write_text("".join(name + "\n" for name in result["missing"]))
    print(f"Historical bindings {result['bound']}/{result['total']}, exact signatures "
          f"{result['exact']}/{result['total']} (behavior not measured)")
    for module, row in sorted(result["modules"].items()):
        print(f"  {module:<15} {row['bound']:3}/{row['total']:<3}  {row['exact']:3} exact")
    if result["mismatches"]:
        print("Signature differences in " + ", ".join(sorted(result["mismatches"])))
    if not args.output:
        print("Missing " + ", ".join(result["missing"]))
    if args.strict and result["exact"] != result["total"]:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
