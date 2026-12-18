"""Durable Validation-only selection and complete best checkpoint copies."""
from __future__ import annotations

import os
import shutil

from common import checkpoint_files, event, freeze, read, save_proof, sha, verify_proof, world_size

from branches import SCOPES


def copy_verified(source, destination, expected):
    if sha(source) != expected:
        raise ValueError("Source checkpoint changed: " + str(source))
    if destination.exists():
        if sha(destination) != expected:
            raise ValueError("Existing best file differs; preserve it and use a new work directory: " + str(destination))
        return
    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_name(destination.name + f".{os.getpid()}.copy")
    shutil.copyfile(source, temporary)
    if sha(temporary) != expected:
        raise ValueError("Checkpoint copy failed verification: " + str(temporary))
    os.replace(temporary, destination)


def selection_dir(work, scope):
    return work / "best" if scope == "all" else work / "best" / scope


def select_best(config, work, scope="all"):
    from report import report_dir, validation_report
    result = validation_report(config, work, scope)
    names = checkpoint_files(world_size(config))
    selection = {"run_protocol_sha256": sha(work / "protocol.json"),
        "validation_report_sha256": sha(report_dir(work, scope) / "validation_summary.json"),
        "model_id": config["model_id"], "revision": config["revision"],
        "rule": config["checkpoint_selection"], "test_used_for_selection": False,
        "scope": scope, "branches": {}}
    for branch in SCOPES[scope]:
        epoch = result["selected_epochs"][branch]
        source = work / branch / f"epoch-{epoch}"
        proof = verify_proof(source, names)
        record = {"branch": branch, "epoch": epoch, "source": f"{branch}/epoch-{epoch}",
            "source_complete_sha256": sha(source / "complete.json"),
            "validation_scores_sha256": sha(work / "validation" / branch / f"epoch-{epoch}" / "scores.json"),
            "validation_union_f1": result["summaries"][branch]["union"]["f1"],
            "validation_exact": result["summaries"][branch]["exact_rate"],
            "run_protocol_sha256": selection["run_protocol_sha256"],
            "model_id": config["model_id"], "revision": config["revision"],
            "test_used_for_selection": False, "rule": config["checkpoint_selection"]}
        destination = work / "best" / branch
        freeze(destination / "selection.json", record)
        for name in names:
            copy_verified(source / name, destination / name, proof["sha256"][name])
        save_proof(destination, names + ["selection.json"], branch=branch, epoch=epoch,
            run_protocol_sha256=selection["run_protocol_sha256"])
        selection["branches"][branch] = record
        event("best_checkpoint_saved", branch=branch, epoch=epoch,
            validation_exact=record["validation_exact"], path=str(destination))
    root = selection_dir(work, scope)
    freeze(root / "selection.json", selection)
    save_proof(root, ["selection.json"],
        run_protocol_sha256=selection["run_protocol_sha256"], test_used_for_selection=False)
    return require_best(config, work, scope)


def require_best(config, work, scope="all"):
    """Verify each selected checkpoint and its Validation provenance."""
    from report import report_dir
    root = selection_dir(work, scope)
    validation_file = report_dir(work, scope) / "validation_summary.json"
    proof = verify_proof(root, ["selection.json"])
    selection = read(root / "selection.json")
    protocol_hash = sha(work / "protocol.json")
    if (read(work / "protocol.json")["config"] != config
            or selection["run_protocol_sha256"] != protocol_hash
            or proof["run_protocol_sha256"] != protocol_hash
            or proof["test_used_for_selection"] is not False
            or selection["test_used_for_selection"] is not False
            or selection["rule"] != config["checkpoint_selection"]
            or selection["scope"] != scope
            or set(selection["branches"]) != set(SCOPES[scope])
            or selection["validation_report_sha256"] != sha(validation_file)):
        raise ValueError("Best checkpoint selection or run changed")
    comparison = read(validation_file)
    for branch in SCOPES[scope]:
        folder = work / "best" / branch
        local_proof = verify_proof(folder, checkpoint_files(world_size(config)) + ["selection.json"])
        record = selection["branches"][branch]
        epoch = record["epoch"]
        source = work / branch / f"epoch-{epoch}"
        if (record != read(folder / "selection.json") or record["branch"] != branch
                or local_proof["branch"] != branch or local_proof["epoch"] != epoch
                or local_proof["run_protocol_sha256"] != protocol_hash
                or record["run_protocol_sha256"] != protocol_hash
                or record["source"] != f"{branch}/epoch-{epoch}"
                or record["source_complete_sha256"] != sha(source / "complete.json")
                or epoch != comparison["selected_epochs"][branch]
                or record["validation_union_f1"] != comparison["summaries"][branch]["union"]["f1"]
                or record["validation_exact"] != comparison["summaries"][branch]["exact_rate"]
                or record["validation_scores_sha256"] != sha(work / "validation" / branch / f"epoch-{epoch}" / "scores.json")):
            raise ValueError("Best checkpoint provenance changed: " + branch)
        source_proof = read(source / "complete.json")
        if any(local_proof["sha256"][name] != expected for name, expected in source_proof["sha256"].items()):
            raise ValueError("Best checkpoint differs from the selected source")
    return selection
