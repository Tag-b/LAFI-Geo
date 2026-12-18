"""Matched four-arm SolidGeoCDL Validation500 and held-out Test500 comparison."""
from __future__ import annotations
import csv
import io
import json
from common import checkpoint_files,freeze,freeze_text,read,rows,sha,verify_proof,world_size
from branches import DESCRIPTIONS, SCOPES, assert_initializations
EVALUATION_FILES=["protocol.json","scores.json","predictions.jsonl"]

def score(predictions, references):
    from evaluation.cdl_metrics import METRIC_VERSION, score_rows, assess_test, aggregate
    if references and "structure" in references[0]["target_cdl"]:
        from evaluation.sgdp_metrics import score as native_score
        from evaluation.geometric_equivalence import score_equivalent
        result = native_score(predictions, references)
        result["summary"]["geometric_equivalence"] = score_equivalent(predictions, references)
        return result
    from evaluation.cdl import schema as schema
    # Main metrics use the pinned parser/validator and unchanged scoring functions.
    main = score_rows(predictions, [{"id": r["id"], "cdl": r["target_cdl"]}
                                   for r in references], show_progress=False)
    reference = {r["id"]: r for r in references}
    legacy = [{"id": r["id"], **assess_test(r["text"], reference[r["id"]]["target_cdl"], schema)}
              for r in predictions]
    summary = {key: value for key, value in main.items() if key != "details"}
    summary["exact_rate"] = main["strict_exact_rate"]
    summary["quantity_f1"] = aggregate(legacy)["quantity_f1"]
    summary["historical_raw_fact_f1"] = aggregate(legacy)["f1"]
    summary["metric_version"] = METRIC_VERSION
    return {"summary": summary, "details": main["details"],
            "historical_raw_details": legacy}


def export_predictions(path, predictions):
    freeze_text(path, "".join(json.dumps({"id": r["id"], "text": r["text"]},
                                       ensure_ascii=False) + "\n" for r in predictions))


def verified_scores(config, work, folder, checkpoint, branch, epoch, split):
    proof = verify_proof(folder, EVALUATION_FILES)
    protocol = read(folder / "protocol.json")
    identity = (read(work / "test_inputs.json") if split == "test"
                else read(work / "protocol.json"))["inputs"][split]
    expected_ids = {r["id"] for r in identity}
    if (protocol["checkpoint_sha256"] != sha(checkpoint / "complete.json")
            or protocol["run_protocol_sha256"] != sha(work / "protocol.json")
            or protocol["world_size"] != world_size(config)
            or protocol["branch"] != branch or protocol["epoch"] != epoch or protocol["split"] != split
            or protocol["gold_used_in_generation"] is not False
            or proof["count"] != config[split + "_count"]
            or len(expected_ids) != config[split + "_count"]
            or set(proof["parts_sha256"]) != expected_ids):
        raise ValueError("Evaluation used a different checkpoint/run/split")
    if split == "test" and (
            protocol["best_branch_selection_sha256"] != sha(checkpoint / "selection.json")
            or protocol["test_inputs_sha256"] != sha(work / "test_inputs.json")):
        raise ValueError("Test evaluation does not match the frozen best selection")
    predictions = rows(folder / "predictions.jsonl")
    if len(predictions) != len(expected_ids) or {r["id"] for r in predictions} != expected_ids:
        raise ValueError("Incomplete or duplicate prediction export")
    exported = {r["id"]: r["text"] for r in predictions}
    for name, expected in proof["parts_sha256"].items():
        path = folder / "parts" / (name + ".json")
        if sha(path) != expected or read(path)["text"] != exported[name]:
            raise ValueError("Prediction changed after evaluation")
    report = read(folder / "scores.json")
    if len(report["details"]) != len(expected_ids) or {r["id"] for r in report["details"]} != expected_ids:
        raise ValueError("Incomplete or duplicate scored sample IDs")
    return report


def flat_metrics(summary):
    if "structure" in summary["fields"]:
        return {**{f"{field.title()} F1": summary["fields"][field]["f1"] for field in ("points", "lines", "planes", "circles", "structure", "semantics")},
                "Union F1": summary["union"]["f1"], "Exact": summary["exact_rate"],
                "Geometric-equivalent Union F1": summary["geometric_equivalence"]["union"]["f1"],
                "Geometric-equivalent Exact": summary["geometric_equivalence"]["exact_rate"]}
    return {"Construction F1": summary["fields"]["construction_cdl"]["f1"],
            "Text F1": summary["fields"]["text_cdl"]["f1"],
            "Image F1": summary["fields"]["image_cdl"]["f1"],
            "Union F1": summary["union"]["f1"], "CDL Valid": summary["valid_rate"],
            "Exact": summary["exact_rate"], "Quantity F1 (historical diagnostic)": summary["quantity_f1"]}


def write_table(work, stem, entries, notes):
    columns = ["branch", "epoch", *flat_metrics(entries[0][2])]
    stream = io.StringIO(newline="")
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(columns)
    markdown = ["| " + " | ".join(columns) + " |", "| " + " | ".join(["---"] * len(columns)) + " |"]
    for branch, epoch, summary in entries:
        row = [branch, epoch, *flat_metrics(summary).values()]
        writer.writerow(row)
        markdown.append("| " + " | ".join(str(x) if i < 2 else f"{x:.2%}"
                                             for i, x in enumerate(row)) + " |")
    freeze_text(work / (stem + ".csv"), stream.getvalue())
    freeze_text(work / (stem + ".md"), "\n".join(markdown + ["", *notes, ""]))


def paired(base, candidate):
    left = {r["id"]: r for r in base["details"]}
    right = {r["id"]: r for r in candidate["details"]}
    if not left or set(left) != set(right):
        raise ValueError("Paired scoring IDs differ")
    return {"repaired_ids": [k for k in left if not left[k]["strict_exact"] and right[k]["strict_exact"]],
            "damaged_ids": [k for k in left if left[k]["strict_exact"] and not right[k]["strict_exact"]]}


def report_dir(work, scope):
    return work if scope == "all" else work / scope


def validation_report(config, work, scope="all"):
    branches = SCOPES[scope]
    destination = report_dir(work, scope)
    world = world_size(config)
    reports, selected, history, contracts, initial = {}, {}, {}, {}, {}
    entries = []
    for branch in branches:
        folder = work / branch
        proof = verify_proof(folder, ["contract.json", "trainable.json"])
        contract = read(folder / "contract.json")
        if (proof["epochs"] != config["epochs"] or proof["world_size"] != world
                or contract["run_protocol_sha256"] != sha(work / "protocol.json")
                or contract["branch"] != branch):
            raise ValueError("Wrong training budget or branch protocol")
        contracts[branch] = {k: v for k, v in contract.items() if k != "branch"}
        initial[branch] = read(folder / "trainable.json")
        choices = []
        for epoch in range(1, config["epochs"] + 1):
            checkpoint = folder / f"epoch-{epoch}"
            cp = verify_proof(checkpoint, checkpoint_files(world))
            if (cp["world_size"] != world or cp["epoch"] != epoch
                    or cp["contract_sha256"] != sha(folder / "contract.json")):
                raise ValueError("Checkpoint contract changed")
            scored = verified_scores(config, work, work / "validation" / branch / f"epoch-{epoch}",
                                     checkpoint, branch, epoch, "validation")
            choices.append((epoch, scored))
            entries.append((branch, epoch, scored["summary"]))
        epoch, best = max(choices, key=lambda pair: (pair[1]["summary"]["union"]["f1"],
                                                    pair[1]["summary"]["exact_rate"], -pair[0]))
        reports[branch], selected[branch] = best, epoch
        history[branch] = [{"epoch": e, "summary": r["summary"]} for e, r in choices]
    if any(value != contracts[branches[0]] for value in contracts.values()):
        raise ValueError("The branches have different training contracts")
    assert_initializations(initial)
    metrics = {b: flat_metrics(r["summary"]) for b, r in reports.items()}
    result = {"status": "VALIDATION_COMPLETE", "split": "validation", "scope": scope, "test_enabled": True,
              "selected_epochs": selected, "summaries": {b: r["summary"] for b, r in reports.items()},
              "validation_history": history, "training_contract": contracts[branches[0]],
              "checkpoint_selection": config["checkpoint_selection"], "test_used_for_selection": False,
              "branch_descriptions": {b: DESCRIPTIONS[b] for b in branches},
              "trainable_parameters": {b: {k: initial[b][k] for k in
                    ("lora_parameters", "spatial_parameters", "ds_fgi_parameters", "adapter_parameters")}
                    for b in branches},
              "note": "Validation selects the checkpoint for each branch before Test."}
    if scope == "all":
        result.update(baseline_retrained=True,
                      metric_deltas_vs_0={b: {k: v - metrics["0"][k] for k, v in metrics[b].items()}
                                          for b in ("A", "B", "AB")},
                      metric_deltas_AB_vs_A={k: v - metrics["A"][k] for k, v in metrics["AB"].items()},
                      paired_AB_vs_A=paired(reports["A"], reports["AB"]),
                      paired_vs_0={b: paired(reports["0"], reports[b]) for b in ("A", "B", "AB")})
    freeze(destination / "validation_summary.json", result)
    write_table(destination, "validation_history", entries,
                [f"Fixed {config['dataset_name']} split; seed {config['seed']}; 3 epochs per branch.",
                 "Each branch independently selects by Validation strict Union F1, then Exact, then the earlier epoch."])
    return result


def final_report(config, work, scope="all"):
    from checkpoints import require_best, selection_dir

    branches = SCOPES[scope]
    destination = report_dir(work, scope)
    selection = require_best(config, work, scope)
    epochs = {branch: selection["branches"][branch]["epoch"] for branch in branches}
    reports = {
        branch: verified_scores(config, work, work / "test" / branch, work / "best" / branch,
                                branch, epochs[branch], "test")
        for branch in branches
    }
    summaries = {branch: reports[branch]["summary"] for branch in branches}
    metrics = {branch: flat_metrics(summaries[branch]) for branch in branches}
    contrasts = (("0", "A"), ("0", "B"), ("0", "AB"), ("A", "AB"), ("B", "AB"))
    comparisons = {
        f"{candidate} vs {baseline}": {
            "deltas_percentage_points": {
                name: 100 * (metrics[candidate][name] - value)
                for name, value in metrics[baseline].items()
            },
            **paired(reports[baseline], reports[candidate]),
        }
        for baseline, candidate in contrasts if baseline in metrics and candidate in metrics
    }
    result = {
        "status": "EVALUATION_COMPLETE",
        "split": "test", "scope": scope, "selected_epochs": epochs, "summaries": summaries,
        "seed": config["seed"], "epochs": config["epochs"], "model_id": config["model_id"],
        "dataset": config["dataset"], "test_count": config["test_count"],
        "checkpoint_selection": config["checkpoint_selection"], "test_used_for_selection": False,
        "branch_descriptions": {b: DESCRIPTIONS[b] for b in branches}, "comparisons": comparisons,
        "run_protocol_sha256": sha(work / "protocol.json"),
        "best_selection_sha256": sha(selection_dir(work, scope) / "complete.json"),
        "test_inputs_sha256": sha(work / "test_inputs.json"),
    }
    notes = [
        "Fixed held-out test split. Checkpoints selected independently on validation.",
        "B: LoRA + DS-FGI (DeepStack Fine-Grained Injection). AB: LoRA + LSConv followed by DS-FGI (DeepStack Fine-Grained Injection).",
        "Geometry parsing metrics are computed from the fixed references.",
    ]
    if scope == "all":
        notes.insert(1, "0: language LoRA. A: LoRA + LSConv.")
    write_table(destination, "test_comparison", [(branch, epochs[branch], summaries[branch]) for branch in branches], notes)
    columns = ["comparison", *metrics[branches[0]]]
    stream = io.StringIO(newline="")
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(columns)
    markdown = ["| " + " | ".join(columns) + " |", "| " + " | ".join(["---"] * len(columns)) + " |"]
    for contrast, comparison in comparisons.items():
        values = list(comparison["deltas_percentage_points"].values())
        writer.writerow([contrast, *values])
        markdown.append("| " + " | ".join([contrast, *[f"{value:+.2f}" for value in values]]) + " |")
    freeze_text(destination / "ablation_deltas.csv", stream.getvalue())
    freeze_text(destination / "ablation_deltas.md", "\n".join(markdown + ["", "Percentage-point changes on the held-out test set.", ""]))
    freeze(destination / "final_summary.json", result)
    return result
