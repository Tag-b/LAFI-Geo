"""Conservative, label-independent source/image grouping for GDP split isolation."""
from collections import defaultdict
from pathlib import Path
import re
from common import digest


def grouping(records, images):
    parent = {r["diagram"]: r["diagram"] for r in records}
    def find(key):
        while parent[key] != key:
            parent[key] = parent[parent[key]]
            key = parent[key]
        return key
    seen = {}
    for row in records:
        name = row["diagram"]
        stem = re.sub(r"_(?:auxiliary|img\d+)$", "", Path(name).stem)
        for key in (("sha256", images[name]["sha256"]), ("filename_stem", stem)):
            if key in seen:
                parent[find(name)] = find(seen[key])
            else:
                seen[key] = name
    groups = defaultdict(list)
    for row in records:
        groups[find(row["diagram"])].append(row)
    return {digest(sorted(r["diagram"] for r in values)): values for values in groups.values()}
