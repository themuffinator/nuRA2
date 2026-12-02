#!/usr/bin/env python3
"""
nuRA2 Retail Parity Audit Tool (RA2-01).

Compares locally extracted retail Red Alert 2 rules.ini / art.ini (read-only,
never committed) against mods/ra2/rules/*.yaml and mods/ra2/weapons/*.yaml.

Usage:
    python tools/ra2_parity_audit.py [--retail-dir .tmp/retail] [--markdown OUT.md]
"""

from __future__ import annotations

import argparse
import os
import re
import sys
from collections import OrderedDict
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional, Tuple


# ---------------------------------------------------------------------------
# Retail INI parser (Westwood rules.ini / art.ini)
# ---------------------------------------------------------------------------

def parse_ini(path: Path) -> Dict[str, Dict[str, str]]:
    """Parse a Westwood INI file preserving section order (lowercased keys)."""
    sections: Dict[str, Dict[str, str]] = OrderedDict()
    current_name: Optional[str] = None
    current: Optional[Dict[str, str]] = None

    raw = path.read_text(encoding="latin-1", errors="replace")
    for line in raw.splitlines():
        # Strip inline semicolon comments
        if ";" in line:
            line = line.split(";", 1)[0]
        line = line.strip()
        if not line:
            continue
        if line.startswith("[") and "]" in line:
            name = line[1:line.index("]")].strip()
            key = name.lower()
            if key not in sections:
                sections[key] = OrderedDict()
                sections[key]["__raw_name__"] = name
            current_name = key
            current = sections[key]
            continue
        if current is None:
            continue
        if "=" in line:
            k, v = line.split("=", 1)
            k = k.strip().lower()
            v = v.strip()
            if k:
                current[k] = v
    return sections


def parse_ini_list(section: Dict[str, str]) -> List[str]:
    """Return ordered values from a numbered INI type list (e.g. [BuildingTypes])."""
    items: List[str] = []
    for k, v in section.items():
        if k == "__raw_name__":
            continue
        if v:
            items.append(v.strip())
    return items


def ini_bool(val: Optional[str], default: bool = False) -> bool:
    if val is None:
        return default
    v = val.strip().lower()
    if v in ("yes", "true", "1"):
        return True
    if v in ("no", "false", "0"):
        return False
    return default


def ini_int(val: Optional[str]) -> Optional[int]:
    if val is None:
        return None
    try:
        return int(float(val.strip().rstrip("%")))
    except ValueError:
        return None


def ini_float(val: Optional[str]) -> Optional[float]:
    if val is None:
        return None
    try:
        return float(val.strip().rstrip("%"))
    except ValueError:
        return None


# ---------------------------------------------------------------------------
# OpenRA MiniYAML parser + inheritance resolver
# ---------------------------------------------------------------------------

@dataclass
class YamlNode:
    key: str
    value: str = ""
    children: List["YamlNode"] = field(default_factory=list)


def parse_miniyaml_file(path: Path) -> List[YamlNode]:
    roots: List[YamlNode] = []
    stack: List[Tuple[int, YamlNode]] = []

    text = path.read_text(encoding="utf-8", errors="replace")
    for raw_line in text.splitlines():
        # Strip comments outside quotes (MiniYAML uses # for comments)
        stripped_leading = raw_line.lstrip("\t ")
        if not stripped_leading or stripped_leading.startswith("#"):
            continue
        # Count leading tabs (MiniYAML indents with tabs; fall back to 4 spaces if any)
        tabs = 0
        spaces = 0
        for ch in raw_line:
            if ch == "\t":
                tabs += 1
            elif ch == " ":
                spaces += 1
            else:
                break
        indent = tabs + spaces // 4

        content = raw_line.strip()
        if "#" in content:
            # Strip trailing inline comment preceded by whitespace
            m = re.search(r"\s+#", content)
            if m:
                content = content[:m.start()].rstrip()

        if ":" in content:
            k, v = content.split(":", 1)
            key = k.strip()
            val = v.strip()
        else:
            key = content.strip()
            val = ""

        node = YamlNode(key=key, value=val)
        while stack and stack[-1][0] >= indent:
            stack.pop()
        if not stack:
            roots.append(node)
        else:
            stack[-1][1].children.append(node)
        stack.append((indent, node))

    return roots


def merge_nodes(base: List[YamlNode], overlay: List[YamlNode]) -> List[YamlNode]:
    """Merge OpenRA MiniYAML child node lists with -Removal support."""
    result: OrderedDict[str, YamlNode] = OrderedDict()
    for n in base:
        result[n.key] = YamlNode(n.key, n.value, [copy_node(c) for c in n.children])

    for n in overlay:
        if n.key.startswith("-"):
            target = n.key[1:]
            result.pop(target, None)
            continue
        if n.key in result:
            existing = result[n.key]
            new_val = n.value if n.value != "" else existing.value
            new_children = merge_nodes(existing.children, n.children)
            result[n.key] = YamlNode(n.key, new_val, new_children)
        else:
            result[n.key] = copy_node(n)

    return list(result.values())


def copy_node(n: YamlNode) -> YamlNode:
    return YamlNode(n.key, n.value, [copy_node(c) for c in n.children])


def load_miniyaml_tree(paths: List[Path]) -> Dict[str, YamlNode]:
    """Load and resolve MiniYAML files with Inherits/@Inherits support."""
    raw_defs: Dict[str, YamlNode] = OrderedDict()
    for p in paths:
        for root in parse_miniyaml_file(p):
            k = root.key.lower()
            if k in raw_defs:
                merged = merge_nodes(raw_defs[k].children, root.children)
                raw_defs[k] = YamlNode(root.key, root.value or raw_defs[k].value, merged)
            else:
                raw_defs[k] = root

    resolved: Dict[str, YamlNode] = {}
    resolving: set[str] = set()

    def resolve(key_lower: str) -> YamlNode:
        if key_lower in resolved:
            return resolved[key_lower]
        if key_lower in resolving or key_lower not in raw_defs:
            return YamlNode(key_lower)
        resolving.add(key_lower)
        node = raw_defs[key_lower]

        acc: List[YamlNode] = []
        own_non_inherit: List[YamlNode] = []
        for ch in node.children:
            if ch.key == "Inherits" or ch.key.startswith("Inherits@"):
                parent_key = ch.value.strip().lower()
                if parent_key in raw_defs:
                    parent = resolve(parent_key)
                    acc = merge_nodes(acc, parent.children)
            else:
                own_non_inherit.append(ch)

        merged_children = merge_nodes(acc, own_non_inherit)
        out = YamlNode(node.key, node.value, merged_children)
        resolved[key_lower] = out
        resolving.remove(key_lower)
        return out

    for k in list(raw_defs.keys()):
        resolve(k)

    return resolved


def get_trait(actor: YamlNode, trait_name: str) -> Optional[YamlNode]:
    for ch in actor.children:
        if ch.key == trait_name:
            return ch
    return None


def get_traits_prefix(actor: YamlNode, prefix: str) -> List[YamlNode]:
    out = []
    for ch in actor.children:
        if ch.key == prefix or ch.key.startswith(prefix + "@"):
            out.append(ch)
    return out


def get_field(node: Optional[YamlNode], field_name: str) -> Optional[str]:
    if node is None:
        return None
    for ch in node.children:
        if ch.key == field_name:
            return ch.value
    return None


def parse_wdist_cells(val: Optional[str]) -> Optional[float]:
    """Parse OpenRA WDist like '5c0', '4c512', '5120', '0' into cells."""
    if not val:
        return None
    s = val.strip().lower()
    if "c" in s:
        parts = s.split("c", 1)
        try:
            cells = int(parts[0])
            sub = int(parts[1]) if parts[1] else 0
            return cells + sub / 1024.0
        except ValueError:
            return None
    try:
        return int(s) / 1024.0
    except ValueError:
        return None


def parse_foundation(val: Optional[str]) -> Optional[Tuple[int, int]]:
    """Parse art.ini Foundation=NxM (or 0x0) into (X, Y) dimensions."""
    if not val:
        return None
    m = re.match(r"^\s*(\d+)\s*x\s*(\d+)\s*$", val.strip(), re.IGNORECASE)
    if not m:
        return None
    return int(m.group(1)), int(m.group(2))


def parse_dimensions(val: Optional[str]) -> Optional[Tuple[int, int]]:
    if not val:
        return None
    parts = [p.strip() for p in val.split(",")]
    if len(parts) != 2:
        return None
    try:
        return int(parts[0]), int(parts[1])
    except ValueError:
        return None


# ---------------------------------------------------------------------------
# Audit Logic
# ---------------------------------------------------------------------------

def get_actor_art(actor_id: str, rules: Dict[str, Dict[str, str]], art: Dict[str, Dict[str, str]]) -> Dict[str, str]:
    sec = rules.get(actor_id.lower(), {})
    img = sec.get("image", actor_id).lower()
    return art.get(img, art.get(actor_id.lower(), {}))


def is_playable_faction_owner(owner_str: Optional[str]) -> bool:
    if not owner_str:
        return False
    tokens = {t.strip().lower() for t in owner_str.split(",")}
    playable = {
        "british", "french", "germans", "americans", "alliance",
        "russians", "confederation", "africans", "arabs",
    }
    return bool(tokens & playable)


def run_audit(repo_root: Path, retail_dir: Path) -> dict:
    rules_path = retail_dir / "rules.ini"
    art_path = retail_dir / "art.ini"
    if not rules_path.exists() or not art_path.exists():
        raise FileNotFoundError(
            f"Retail rules.ini / art.ini not found in {retail_dir}. "
            "Extract them first via OpenRA.Utility --extract rules.ini art.ini."
        )

    rules_ini = parse_ini(rules_path)
    art_ini = parse_ini(art_path)

    mod_rules_dir = repo_root / "mods" / "ra2" / "rules"
    mod_weapons_dir = repo_root / "mods" / "ra2" / "weapons"

    # Follow mod.yaml load order for rules
    mod_yaml = (repo_root / "mods" / "ra2" / "mod.yaml").read_text(encoding="utf-8")
    rule_files: List[Path] = []
    weapon_files: List[Path] = []
    section = None
    for line in mod_yaml.splitlines():
        s = line.strip()
        if s == "Rules:":
            section = "rules"
            continue
        elif s == "Weapons:":
            section = "weapons"
            continue
        elif line and not line[0].isspace():
            section = None
            continue
        if section == "rules" and s.startswith("ra2|"):
            rule_files.append(repo_root / "mods" / "ra2" / s[4:])
        elif section == "weapons" and s.startswith("ra2|"):
            weapon_files.append(repo_root / "mods" / "ra2" / s[4:])

    if not weapon_files:
        weapon_files = sorted(mod_weapons_dir.glob("*.yaml"))

    yaml_actors = load_miniyaml_tree(rule_files)
    yaml_weapons = load_miniyaml_tree(weapon_files)

    categories = {
        "Infantry": parse_ini_list(rules_ini.get("infantrytypes", {})),
        "Vehicle": parse_ini_list(rules_ini.get("vehicletypes", {})),
        "Aircraft": parse_ini_list(rules_ini.get("aircrafttypes", {})),
        "Building": parse_ini_list(rules_ini.get("buildingtypes", {})),
    }

    report = {
        "counts": {},
        "missing_playable": [],
        "missing_other": [],
        "sight_missing": [],
        "sight_mismatch": [],
        "footprint_mismatch": [],
        "garrison_buildings_retail": [],
        "garrison_buildings_missing_in_yaml": [],
        "garrison_infantry_retail": [],
        "wall_issues": [],
        "stat_mismatches": [],
        "weapon_mismatches": [],
        "world_shroud_checks": [],
    }

    # Check player shroud / fog settings
    player_node = yaml_actors.get("player")
    if player_node:
        shroud = get_trait(player_node, "Shroud")
        fog_enabled = get_field(shroud, "FogCheckboxEnabled")
        report["world_shroud_checks"].append({
            "check": "Player.Shroud.FogCheckboxEnabled",
            "actual": fog_enabled if fog_enabled is not None else "true (engine default)",
            "expected_classic_ra2": "false (classic RA2 has permanent explored shroud, no fog of war)",
        })

    # Audit every category
    for cat, ids in categories.items():
        total = 0
        present = 0
        playable_total = 0
        playable_present = 0

        for raw_id in ids:
            key = raw_id.lower()
            sec = rules_ini.get(key)
            if not sec:
                continue
            total += 1
            playable = is_playable_faction_owner(sec.get("owner")) and ini_int(sec.get("techlevel")) not in (None, -1)
            if playable:
                playable_total += 1

            actor = yaml_actors.get(key)
            if actor is None:
                entry = {
                    "id": raw_id,
                    "category": cat,
                    "name": sec.get("name", ""),
                    "owner": sec.get("owner", ""),
                    "techlevel": sec.get("techlevel", ""),
                }
                if playable:
                    report["missing_playable"].append(entry)
                else:
                    report["missing_other"].append(entry)
                continue

            present += 1
            if playable:
                playable_present += 1

            art_sec = get_actor_art(raw_id, rules_ini, art_ini)
            actor_name = sec.get("name", raw_id)

            # 1. Sight / RevealsShroud audit
            ini_sight = ini_int(sec.get("sight"))
            rs_trait = get_trait(actor, "RevealsShroud")
            yaml_sight = parse_wdist_cells(get_field(rs_trait, "Range")) if rs_trait else None

            if ini_sight is not None and ini_sight > 0:
                if rs_trait is None or yaml_sight is None or yaml_sight <= 0:
                    report["sight_missing"].append({
                        "id": raw_id,
                        "category": cat,
                        "name": actor_name,
                        "playable": playable,
                        "retail_sight": ini_sight,
                        "yaml_sight": yaml_sight,
                    })
                elif abs(yaml_sight - ini_sight) > 0.01:
                    report["sight_mismatch"].append({
                        "id": raw_id,
                        "category": cat,
                        "name": actor_name,
                        "playable": playable,
                        "retail_sight": ini_sight,
                        "yaml_sight": yaml_sight,
                    })

            # 2. Building footprint & foundation audit
            if cat == "Building":
                retail_found = parse_foundation(art_sec.get("foundation"))
                bldg_trait = get_trait(actor, "Building")
                yaml_dims = parse_dimensions(get_field(bldg_trait, "Dimensions"))
                if retail_found and retail_found != (0, 0) and yaml_dims:
                    if retail_found != yaml_dims:
                        report["footprint_mismatch"].append({
                            "id": raw_id,
                            "name": actor_name,
                            "playable": playable,
                            "retail_foundation": f"{retail_found[0]}x{retail_found[1]}",
                            "yaml_dimensions": f"{yaml_dims[0]}x{yaml_dims[1]}",
                            "yaml_footprint": get_field(bldg_trait, "Footprint") or "",
                        })

            # 3. Garrisonable buildings audit
            if cat == "Building" and ini_bool(sec.get("canbeoccupied")):
                max_occ = ini_int(sec.get("maxnumberoccupants")) or 0
                g_trait = get_trait(actor, "Garrisonable")
                yaml_max_occ = ini_int(get_field(g_trait, "MaxOccupants")) if g_trait is not None else None
                has_garrison = g_trait is not None and (yaml_max_occ is None or yaml_max_occ == max_occ)
                entry = {
                    "id": raw_id,
                    "name": actor_name,
                    "max_occupants": max_occ,
                    "yaml_max_occupants": yaml_max_occ,
                    "strength": ini_int(sec.get("strength")),
                    "armor": sec.get("armor", ""),
                    "has_yaml_garrison": has_garrison,
                }
                report["garrison_buildings_retail"].append(entry)
                if not has_garrison:
                    report["garrison_buildings_missing_in_yaml"].append(entry)

            # 4. Occupier infantry audit
            if cat == "Infantry" and ini_bool(sec.get("occupier")):
                report["garrison_infantry_retail"].append({
                    "id": raw_id,
                    "name": actor_name,
                    "playable": playable,
                    "occupy_weapon": sec.get("occupyweapon", ""),
                    "elite_occupy_weapon": sec.get("eliteoccupyweapon", ""),
                    "has_garrisoner_trait": get_trait(actor, "Garrisoner") is not None,
                })

            # 5. Wall audit
            if cat == "Building" and ini_bool(sec.get("wall")):
                issues = []
                retail_crushable = ini_bool(sec.get("crushable"))
                yaml_crushable = get_trait(actor, "Crushable") is not None
                if retail_crushable and not yaml_crushable:
                    issues.append("missing Crushable trait (retail Crushable=yes)")
                retail_hp = ini_int(sec.get("strength"))
                yaml_hp = ini_int(get_field(get_trait(actor, "Health"), "HP"))
                if retail_hp is not None and yaml_hp is not None and retail_hp != yaml_hp:
                    issues.append(f"HP {yaml_hp} vs retail {retail_hp}")
                retail_cost = ini_int(sec.get("cost"))
                yaml_cost = ini_int(get_field(get_trait(actor, "Valued"), "Cost"))
                if retail_cost is not None and yaml_cost is not None and retail_cost != yaml_cost:
                    issues.append(f"Cost {yaml_cost} vs retail {retail_cost}")
                retail_armor = (sec.get("armor") or "").lower()
                yaml_armor = (get_field(get_trait(actor, "Armor"), "Type") or "").lower()
                if retail_armor and yaml_armor and retail_armor != yaml_armor:
                    issues.append(f"Armor '{yaml_armor}' vs retail '{retail_armor}'")
                # OpenRA RequiresBuildableArea.Adjacent uses <= distance (1 = touching),
                # which equals retail RA2 Adjacent + 1 (0 = touching, 8 = 8-cell gap).
                req_build = get_trait(actor, "RequiresBuildableArea")
                yaml_adj = ini_int(get_field(req_build, "Adjacent"))
                retail_adj = ini_int(sec.get("adjacent"))
                if playable and retail_adj is not None and yaml_adj is not None and yaml_adj != retail_adj + 1:
                    issues.append(f"Adjacent {yaml_adj} vs expected {retail_adj + 1} (retail {retail_adj})")
                if issues:
                    report["wall_issues"].append({
                        "id": raw_id,
                        "name": actor_name,
                        "playable": playable,
                        "issues": issues,
                    })

            # 6. Core stats audit for playable units & buildings
            if playable:
                diffs = []
                r_cost = ini_int(sec.get("cost"))
                y_cost = ini_int(get_field(get_trait(actor, "Valued"), "Cost"))
                if r_cost is not None and y_cost is not None and r_cost != y_cost:
                    diffs.append(f"Cost: {y_cost} != {r_cost}")

                r_hp = ini_int(sec.get("strength"))
                y_hp = ini_int(get_field(get_trait(actor, "Health"), "HP"))
                if r_hp is not None and y_hp is not None and r_hp != y_hp:
                    diffs.append(f"HP: {y_hp} != {r_hp}")

                r_armor = (sec.get("armor") or "").lower()
                y_armor = (get_field(get_trait(actor, "Armor"), "Type") or "").lower()
                if r_armor and y_armor and r_armor != y_armor:
                    diffs.append(f"Armor: {y_armor} != {r_armor}")

                if cat == "Building":
                    r_power = ini_int(sec.get("power"))
                    y_power = ini_int(get_field(get_trait(actor, "Power"), "Amount"))
                    if r_power is not None and r_power != 0:
                        if y_power is None:
                            diffs.append(f"Power: missing != {r_power}")
                        elif y_power != r_power:
                            diffs.append(f"Power: {y_power} != {r_power}")

                if diffs:
                    report["stat_mismatches"].append({
                        "id": raw_id,
                        "category": cat,
                        "name": actor_name,
                        "diffs": diffs,
                    })

        report["counts"][cat] = {
            "total": total,
            "present": present,
            "playable_total": playable_total,
            "playable_present": playable_present,
        }

    # 7. Audit weapons present in both rules.ini and mods/ra2/weapons/*.yaml
    for wkey, wnode in yaml_weapons.items():
        if wkey.startswith("^"):
            continue
        rsec = rules_ini.get(wkey)
        if not rsec:
            continue
        wdiffs = []
        r_range = ini_float(rsec.get("range"))
        y_range = parse_wdist_cells(get_field(wnode, "Range"))
        if r_range is not None and y_range is not None and abs(r_range - y_range) > 0.25:
            wdiffs.append(f"Range: {y_range:.2f}c != {r_range:.2f}c")

        r_dmg = ini_int(rsec.get("damage"))
        # Find SpreadDamage / HealthPercentageDamage warhead
        wh_nodes = get_traits_prefix(wnode, "Warhead")
        y_dmgs = []
        for wh in wh_nodes:
            if wh.value in ("SpreadDamage", "TargetDamage", "HealthPercentageDamage"):
                d = ini_int(get_field(wh, "Damage"))
                if d is not None:
                    y_dmgs.append(d)
        if r_dmg is not None and y_dmgs and r_dmg != y_dmgs[0]:
            wdiffs.append(f"Damage: {y_dmgs[0]} != {r_dmg}")

        if wdiffs:
            report["weapon_mismatches"].append({
                "weapon": wnode.key,
                "diffs": wdiffs,
            })

    return report


def format_markdown(report: dict) -> str:
    lines: List[str] = []
    lines.append("# Red Alert 2 (v1.006) Retail Parity Audit Report")
    lines.append("")
    lines.append("Generated by `tools/ra2_parity_audit.py` against local retail `rules.ini` and `art.ini`.")
    lines.append("")

    lines.append("## Roster Coverage Summary")
    lines.append("")
    lines.append("| Category | Playable Present / Retail | All Present / Retail |")
    lines.append("| --- | ---: | ---: |")
    for cat, c in report["counts"].items():
        lines.append(
            f"| {cat} | {c['playable_present']} / {c['playable_total']} | {c['present']} / {c['total']} |"
        )
    lines.append("")

    lines.append("## Global Shroud & Fog Checks")
    lines.append("")
    for chk in report["world_shroud_checks"]:
        lines.append(f"- **{chk['check']}**: actual `{chk['actual']}` vs expected `{chk['expected_classic_ra2']}`")
    lines.append("")

    playable_sight_missing = [x for x in report["sight_missing"] if x["playable"]]
    playable_sight_mismatch = [x for x in report["sight_mismatch"] if x["playable"]]
    lines.append(f"## Sight / Line-of-Sight Audit (`RevealsShroud` vs `Sight=`)")
    lines.append("")
    lines.append(
        f"- **Missing `RevealsShroud` (retail `Sight > 0`):** {len(report['sight_missing'])} total "
        f"({len(playable_sight_missing)} playable)"
    )
    lines.append(
        f"- **Mismatched `RevealsShroud.Range`:** {len(report['sight_mismatch'])} total "
        f"({len(playable_sight_mismatch)} playable)"
    )
    lines.append("")
    if playable_sight_missing:
        lines.append("### Playable Actors Missing `RevealsShroud`")
        lines.append("")
        lines.append("| ID | Category | Name | Retail `Sight` |")
        lines.append("| --- | --- | --- | ---: |")
        for x in playable_sight_missing:
            lines.append(f"| `{x['id']}` | {x['category']} | {x['name']} | {x['retail_sight']}c0 |")
        lines.append("")

    if playable_sight_mismatch:
        lines.append("### Playable Actors with Mismatched `RevealsShroud.Range`")
        lines.append("")
        lines.append("| ID | Category | Name | nuRA2 Range | Retail `Sight` |")
        lines.append("| --- | --- | --- | ---: | ---: |")
        for x in playable_sight_mismatch:
            lines.append(
                f"| `{x['id']}` | {x['category']} | {x['name']} | {x['yaml_sight']:.2f}c | {x['retail_sight']}c0 |"
            )
        lines.append("")

    lines.append(f"## Urban Garrisoning Audit (`CanBeOccupied` & `Occupier`)")
    lines.append("")
    lines.append(
        f"- **Retail garrisonable civilian buildings present in `mods/ra2`:** "
        f"{len(report['garrison_buildings_retail'])} total, "
        f"**{len(report['garrison_buildings_missing_in_yaml'])} missing garrison support**"
    )
    lines.append(
        f"- **Retail garrison-capable infantry (`Occupier=yes`):** "
        f"{len(report['garrison_infantry_retail'])}"
    )
    lines.append("")
    if report["garrison_infantry_retail"]:
        lines.append("| Infantry | Name | OccupyWeapon | EliteOccupyWeapon | Has `Garrisoner` |")
        lines.append("| --- | --- | --- | --- | --- |")
        for x in report["garrison_infantry_retail"]:
            lines.append(
                f"| `{x['id']}` | {x['name']} | `{x['occupy_weapon']}` | `{x['elite_occupy_weapon']}` | {x['has_garrisoner_trait']} |"
            )
        lines.append("")

    lines.append(f"## Wall Audit (`Wall=yes`)")
    lines.append("")
    if report["wall_issues"]:
        lines.append("| ID | Name | Playable | Discrepancies |")
        lines.append("| --- | --- | --- | --- |")
        for x in report["wall_issues"]:
            lines.append(f"| `{x['id']}` | {x['name']} | {x['playable']} | {'; '.join(x['issues'])} |")
    else:
        lines.append("No wall stat discrepancies found.")
    lines.append("")

    lines.append(f"## Building Footprint Mismatches (`Building.Dimensions` vs `art.ini` `Foundation`)")
    lines.append("")
    lines.append(f"Total mismatches: **{len(report['footprint_mismatch'])}**")
    lines.append("")
    if report["footprint_mismatch"]:
        lines.append("| ID | Name | Playable | nuRA2 Dimensions | Retail Foundation |")
        lines.append("| --- | --- | --- | --- | --- |")
        for x in report["footprint_mismatch"][:60]:
            lines.append(
                f"| `{x['id']}` | {x['name']} | {x['playable']} | `{x['yaml_dimensions']}` | `{x['retail_foundation']}` |"
            )
        if len(report["footprint_mismatch"]) > 60:
            lines.append(f"| ... | ({len(report['footprint_mismatch']) - 60} more) | | | |")
        lines.append("")

    lines.append(f"## Playable Actor Stat Mismatches (Cost / HP / Armor / Power)")
    lines.append("")
    lines.append(f"Total playable actors with stat mismatches: **{len(report['stat_mismatches'])}**")
    lines.append("")
    if report["stat_mismatches"]:
        lines.append("| ID | Category | Name | Discrepancies |")
        lines.append("| --- | --- | --- | --- |")
        for x in report["stat_mismatches"]:
            lines.append(f"| `{x['id']}` | {x['category']} | {x['name']} | {'; '.join(x['diffs'])} |")
        lines.append("")

    lines.append(f"## Weapon Stat Mismatches (Range / Damage)")
    lines.append("")
    lines.append(f"Total weapons with range/damage mismatches: **{len(report['weapon_mismatches'])}**")
    lines.append("")
    if report["weapon_mismatches"]:
        lines.append("| Weapon | Discrepancies |")
        lines.append("| --- | --- |")
        for x in report["weapon_mismatches"]:
            lines.append(f"| `{x['weapon']}` | {'; '.join(x['diffs'])} |")
        lines.append("")

    if report["missing_playable"]:
        lines.append(f"## Missing Playable Retail Actors ({len(report['missing_playable'])})")
        lines.append("")
        lines.append("| ID | Category | Name | Owner | TechLevel |")
        lines.append("| --- | --- | --- | --- | --- |")
        for x in report["missing_playable"]:
            lines.append(
                f"| `{x['id']}` | {x['category']} | {x['name']} | `{x['owner']}` | `{x['techlevel']}` |"
            )
        lines.append("")

    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(description="Audit nuRA2 YAML rules against retail RA2 rules.ini/art.ini.")
    parser.add_argument("--retail-dir", type=Path, default=Path(".tmp/retail"), help="Directory containing extracted rules.ini and art.ini")
    parser.add_argument("--markdown", type=Path, default=None, help="Optional path to write full Markdown report")
    parser.add_argument("--fail-on-diff", action="store_true", help="Exit with code 1 if playable roster/stat/sight/wall/garrison discrepancies exist")
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parent.parent
    retail_dir = args.retail_dir if args.retail_dir.is_absolute() else (repo_root / args.retail_dir)

    try:
        report = run_audit(repo_root, retail_dir)
    except FileNotFoundError as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2

    md = format_markdown(report)
    if args.markdown:
        out_path = args.markdown if args.markdown.is_absolute() else (repo_root / args.markdown)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(md, encoding="utf-8")
        print(f"Wrote audit report to {out_path}")

    # Print concise summary to stdout
    print("=== nuRA2 Retail Parity Audit Summary ===")
    for cat, c in report["counts"].items():
        print(f"  {cat:10s}: playable {c['playable_present']:3d}/{c['playable_total']:3d} | all {c['present']:3d}/{c['total']:3d}")
    print(f"  Sight missing      : {len(report['sight_missing'])} total ({sum(1 for x in report['sight_missing'] if x['playable'])} playable)")
    print(f"  Sight mismatched   : {len(report['sight_mismatch'])} total ({sum(1 for x in report['sight_mismatch'] if x['playable'])} playable)")
    print(f"  Footprint mismatch : {len(report['footprint_mismatch'])} buildings")
    print(f"  Garrison buildings : {len(report['garrison_buildings_missing_in_yaml'])}/{len(report['garrison_buildings_retail'])} missing garrison support")
    print(f"  Garrison infantry  : {len(report['garrison_infantry_retail'])} retail occupiers")
    print(f"  Wall discrepancies : {len(report['wall_issues'])} walls")
    print(f"  Playable stat diffs: {len(report['stat_mismatches'])} actors")
    print(f"  Weapon stat diffs  : {len(report['weapon_mismatches'])} weapons")
    print(f"  Missing playable   : {len(report['missing_playable'])} actors")
    if args.fail_on_diff:
        has_diff = any([
            report["missing_playable"],
            any(x["playable"] for x in report["sight_missing"]),
            any(x["playable"] for x in report["sight_mismatch"]),
            report["garrison_buildings_missing_in_yaml"],
            report["wall_issues"],
            report["stat_mismatches"],
        ])
        if has_diff:
            return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
