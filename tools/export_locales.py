"""Deterministically extract catalog literals and metadata without importing the app."""
import argparse
import ast
import hashlib
import json
from pathlib import Path


def extract(root):
    tree = ast.parse((root / "halo/i18n.py").read_text(encoding="utf-8-sig"))
    registry = next(n.value for n in tree.body if isinstance(n, ast.Assign)
                    and any(isinstance(t, ast.Name) and t.id == "LANGUAGES" for t in n.targets))
    result = {}
    for key, call in zip(registry.keys, registry.values):
        code = ast.literal_eval(key)
        source = root / "halo/locales" / (call.args[1].value.id + ".py")
        catalog_tree = ast.parse(source.read_text(encoding="utf-8-sig"))
        catalog = next(ast.literal_eval(n.value) for n in catalog_tree.body
                       if isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == "MESSAGES" for t in n.targets))
        kw = {k.arg: k.value for k in call.keywords}
        result[code + ".json"] = {"code": code, "name": ast.literal_eval(call.args[0]),
            "plural_rule": kw["plural_rule"].id if "plural_rule" in kw else "one_other",
            "plural_forms": ast.literal_eval(kw["plural_forms"]) if "plural_forms" in kw else ["one", "other"],
            "windows_primary_ids": ast.literal_eval(kw["windows_primary_ids"]) if "windows_primary_ids" in kw else [],
            "windows_language_ids": ast.literal_eval(kw["windows_language_ids"]) if "windows_language_ids" in kw else [],
            "source_lf_sha256": hashlib.sha256(source.read_text(encoding="utf-8-sig").encode("utf-8")).hexdigest(), "messages": catalog}
    expected = set(result["en.json"]["messages"])
    for name, catalog in result.items():
        if set(catalog["messages"]) != expected:
            raise ValueError("Catalog key mismatch: " + name)
    return {name: json.dumps(data, ensure_ascii=True, sort_keys=True, indent=2) + "\n"
            for name, data in sorted(result.items())}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    destination = args.root / "src/HaloBattery.Core/Localization/Catalogs"
    generated = extract(args.root)
    if {p.name for p in destination.glob("*.json")} - generated.keys():
        raise ValueError("Unexpected catalog files; review before removing")
    for name, text in generated.items():
        path = destination / name
        if args.check:
            if not path.exists() or path.read_bytes() != text.encode("utf-8"):
                raise ValueError("Catalog differs: " + name)
        else:
            destination.mkdir(parents=True, exist_ok=True)
            path.write_bytes(text.encode("utf-8"))
    print(f"Verified {len(generated)} catalogs" if args.check else f"Exported {len(generated)} catalogs")


if __name__ == "__main__":
    main()
