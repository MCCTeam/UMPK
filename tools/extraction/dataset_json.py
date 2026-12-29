"""Writes the measured dataset tables with many values per line, so a table of small numbers does not need one line per number."""

import json
from pathlib import Path
import sys

LINE_WIDTH = 400


def dumps(document, width=LINE_WIDTH):
    """Returns JSON text with a final newline. Neighboring members share a line until it reaches the width. A member that does not fit on one line spans several lines of its own."""
    # Tuples and number keys become plain JSON first, so a document read back from its file renders the same text.
    return _render(json.loads(json.dumps(document, allow_nan=False)), 0, 0, width) + "\n"


def _render(value, depth, used, width):
    inline = json.dumps(value, allow_nan=False)
    if not isinstance(value, (dict, list)) or not value or 2 * depth + used + len(inline) < width:
        return inline
    child = "  " * (depth + 1)
    if isinstance(value, dict):
        labels = [json.dumps(key) + ": " for key in value]
        members = [label + _render(member, depth + 1, len(label), width) for label, member in zip(labels, value.values())]
    else:
        members = [_render(member, depth + 1, 0, width) for member in value]
    opening, closing = ("{", "}") if isinstance(value, dict) else ("[", "]")
    return f"{opening}\n{child}" + f",\n{child}".join(_fill(members, width - len(child))) + "\n" + "  " * depth + closing


def _fill(members, width):
    """Joins members into lines. A member that already spans several lines stays alone."""
    lines, current = [], ""
    for member in members:
        shared = current + ", " + member if current else member
        if "\n" not in member and len(shared) < width:
            current = shared
            continue
        if current:
            lines.append(current)
        current = "" if "\n" in member else member
        if not current:
            lines.append(member)
    if current:
        lines.append(current)
    return lines


if __name__ == "__main__":
    for name in sys.argv[1:]:
        path = Path(name)
        path.write_text(dumps(json.loads(path.read_text(encoding="utf-8"))), encoding="utf-8")
