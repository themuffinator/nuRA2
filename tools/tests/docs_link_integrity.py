#!/usr/bin/env python3
"""Verify internal Markdown file and heading links across nuRA2 documentation."""

import re
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
LINK = re.compile(r"\]\(([^)\s]+)\)")
FENCE = re.compile(r"^```", re.M)


def slug(heading: str) -> str:
    return re.sub(r"[^\w\- ]", "", heading.strip().lower()).replace(" ", "-")


def strip_code_blocks(text: str) -> str:
    out = []
    in_fence = False
    for line in text.splitlines():
        if line.lstrip().startswith("```"):
            in_fence = not in_fence
            continue
        if not in_fence:
            out.append(line)
    return "\n".join(out)


def headings(text: str) -> set[str]:
    clean = strip_code_blocks(text)
    anchors = {slug(line.lstrip("#")) for line in clean.splitlines() if re.match(r"#{1,6} ", line)}
    anchors.update(re.findall(r'<a\s+id="([^"]+)"', clean))
    return anchors


def iter_docs() -> list[Path]:
    files = [
        ROOT / "README.md",
        ROOT / "AGENTS.md",
        ROOT / "BUILDING.md",
        ROOT / "TECHNICAL.md",
        ROOT / "LICENSING.md",
        ROOT / "CONTRIBUTORS.md",
    ]
    for folder in (ROOT / "docs", ROOT / ".github"):
        if folder.exists():
            files.extend(sorted(folder.rglob("*.md")))
    return [f for f in files if f.exists()]


def main() -> None:
    docs = iter_docs()
    errors = []
    for doc in docs:
        text = strip_code_blocks(doc.read_text(encoding="utf-8"))
        for target in LINK.findall(text):
            if re.match(r"[a-z][a-z0-9+.-]*:", target):
                continue
            base, _, anchor = target.partition("#")
            dest = doc if not base else (doc.parent / base).resolve()
            if not dest.exists():
                errors.append(f"{doc.relative_to(ROOT)} -> missing target {target}")
                continue
            if anchor and dest.suffix == ".md":
                if anchor not in headings(dest.read_text(encoding="utf-8")):
                    errors.append(f"{doc.relative_to(ROOT)} -> missing heading #{anchor} in {dest.relative_to(ROOT)}")

    if errors:
        raise AssertionError("Broken documentation links:\n" + "\n".join(f"  - {e}" for e in errors))

    print(f"docs_link_integrity: ok ({len(docs)} markdown files checked)")


if __name__ == "__main__":
    main()
