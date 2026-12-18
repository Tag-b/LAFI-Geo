"""Load the fixed public downstream benchmarks and align every original image."""
from __future__ import annotations

from pathlib import Path
from common import read, safe_image, sha
from progress import progress


def hilbert(root):
    paths = sorted((root / "hilbertgeo").glob("*.json"), key=lambda path: int(path.stem))
    if len(paths) != 1276:
        raise ValueError("Expected the 1276-question Hilbert-Geo2K release")
    questions, frames, checksums = [], {}, {}
    with progress(total=len(paths), desc="Read Hilbert-Geo2K") as bar:
        for path in paths:
            row = read(path)
            pid = int(row["problem_id"])
            if str(pid) != path.stem:
                raise ValueError("Problem ID/file mismatch")
            refs = row["problem_img"]
            if isinstance(refs, str):
                refs = [refs]
            images, missing, mapped = [], [], False
            for slot, ref in enumerate(refs, 1):
                ref = ref.replace("\\", "/")
                name = Path(ref).name
                options = [ref, "hilbertgeo-img/" + name]
                if Path(name).suffix.lower() in (".jpg", ".jpeg"):
                    options.append("hilbertgeo-img/" + Path(name).with_suffix(".png").name)
                found = next((candidate for candidate in options if safe_image(root, candidate).is_file()), None)
                if found is None:
                    missing.append(slot)
                    continue
                if found not in checksums:
                    checksums[found] = sha(safe_image(root, found))
                checksum = checksums[found]
                image_id = "image_" + checksum
                frame = frames.setdefault(image_id, {"id": image_id, "image_path": found, "image_sha256": checksum})
                images.append({**frame, "image_slot": slot})
                mapped |= found not in options[:2]
            text = (row.get("problem_text_en") or "").strip() or (row.get("problem_text_cn") or "").strip()
            coverage = "text_only_missing_image" if not images else "partial_images" if missing else "mapped_png_unverified" if mapped else "exact_images"
            questions.append({"id": f"hilbert_{pid:05d}", "source_key": path.relative_to(root).as_posix(),
                "question": text, "images": images, "original_image_count": len(refs), "missing_image_slots": missing,
                "input_coverage": coverage, "reference": {"goal_cdl": row["goal_cdl"], "problem_answer": row["problem_answer"]}})
            bar.update(1)
    if len(frames) != 462 or sum(q["reference"]["goal_cdl"].startswith("Value(") for q in questions) != 1093:
        raise ValueError("Hilbert-Geo2K image or numerical-question count differs")
    return questions, sorted(frames.values(), key=lambda row: row["id"])


def solidgeo(root):
    path = root / "SolidGeo.json"
    if sha(path) != "bf79fe816a50e99f00e3fafe538fa557809038312aa2db47d97332dd70e5df04":
        raise ValueError("Expected the pinned SolidGeo annotation file")
    original = read(path)
    if len(original) != 3113:
        raise ValueError("Expected 3113 SolidGeo questions")
    questions, frames, checksums = [], {}, {}
    with progress(total=len(original), desc="Read SolidGeo") as bar:
        for position, (key, row) in enumerate(original.items()):
            paths = [ref.replace("\\", "/") for ref in row["image"]]
            image_ids = []
            for image in paths:
                if not image.startswith("images/"):
                    raise ValueError("Unexpected SolidGeo image path")
                if image not in checksums:
                    checksums[image] = sha(safe_image(root, image))
                checksum = checksums[image]
                image_id = "uimg_" + checksum[:24]
                frames.setdefault(image_id, {"id": image_id, "image_path": image, "image_sha256": checksum})
                if frames[image_id]["image_sha256"] != checksum:
                    raise ValueError("Image ID collision")
                image_ids.append(image_id)
            questions.append({**row, "id": f"solidgeo_{position:05d}", "source_key": key, "image_paths": paths, "image_ids": image_ids})
            bar.update(1)
    if len(checksums) != 5380 or len(frames) != 4966 or sum(len(q["image_paths"]) for q in questions) != 5380:
        raise ValueError("SolidGeo image counts differ from the original release")
    return questions, list(frames.values())
