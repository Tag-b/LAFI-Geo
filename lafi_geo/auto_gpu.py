"""Select four idle GPUs from the configured physical GPU pool."""
from __future__ import annotations

from contextlib import ExitStack
import os
import re
import socket
import subprocess
import time
from xml.etree import ElementTree

from common import event, world_size
from progress import progress
from gpu_idle import device_mapping, number, parse_snapshot, query


IDLE_SECONDS = 1.0
POLL_SECONDS = 0.25
QUERY_ERRORS = (OSError, ValueError, ElementTree.ParseError, subprocess.SubprocessError)


def selected_gpus(config):
    raw = os.environ.get("LAFI_GPU_INDICES", "").split(",")
    uuids = os.environ.get("CUDA_VISIBLE_DEVICES", "").split(",")
    if (len(raw) != world_size(config) or len(uuids) != len(raw)
            or any(index not in tuple(map(str, config["gpu_pool"])) for index in raw)
            or len(set(raw)) != len(raw) or len(set(uuids)) != len(uuids)
            or any(not re.fullmatch(r"GPU-[A-Za-z0-9-]+", uuid) for uuid in uuids)):
        raise RuntimeError("Start through train.py to assign four physical GPUs")
    return dict(zip(map(int, raw), uuids))


def idle_snapshot(config, indices):
    visible = "--id=" + ",".join(map(str, indices))
    mapping = device_mapping(indices, query([
        visible, "--query-gpu=index,uuid", "--format=csv,noheader,nounits",
    ]))
    xml = query([visible, "-q", "-x"])
    nodes = {node.findtext("uuid", "").strip(): node for node in ElementTree.fromstring(xml).findall("gpu")}
    idle = {}
    for index, uuid in mapping.items():
        node = nodes.get(uuid)
        if node is None:
            continue
        try:
            row = parse_snapshot(xml, {index: uuid})[0]
            free = number(node.findtext("fb_memory_usage/free"), "MiB")
        except ValueError:
            continue
        if (not row["processes"] and row["gpu_util_percent"] == 0
                and row["memory_util_percent"] == 0 and row["used_mib"] <= config["maximum_idle_memory_mib"]
                and free >= config["minimum_free_gib"] * 1024):
            idle[index] = uuid
    return idle, mapping


def update_idle_since(since, idle, now):
    return {(index, uuid): since.get((index, uuid), now) for index, uuid in idle.items()}


def wait_for_idle(config, indices, ready, expected=None):
    """Invoke ready only after the same four devices have qualified for the configured window."""
    required = world_size(config)
    starts = {}
    next_log = 0
    event("gpu_wait_start", pool=list(indices), idle_seconds=IDLE_SECONDS, poll_seconds=POLL_SECONDS)
    with progress(total=IDLE_SECONDS, desc="Four GPUs idle", unit="s") as bar:
        while True:
            started = time.monotonic()
            error = None
            try:
                idle, mapping = idle_snapshot(config, indices)
            except FileNotFoundError as exc:
                raise SystemExit(f"nvidia-smi unavailable: {exc}") from exc
            except QUERY_ERRORS as exc:
                idle, mapping = {}, None
                error = str(exc)
            if expected is not None and mapping is not None and mapping != expected:
                raise RuntimeError("Selected physical GPU UUIDs changed during the launch")
            now = time.monotonic()
            # A slow successful query still supplies a valid observation.
            # An unavailable or busy device drops out of idle and loses its timer.
            starts = update_idle_since(starts, idle, now)
            durations = sorted((now - begin for begin in starts.values()), reverse=True)
            elapsed = min(IDLE_SECONDS, durations[required - 1]) if len(durations) >= required else 0
            if elapsed < bar.n:
                bar.n = 0
            bar.update(round(elapsed, 2) - bar.n)
            eligible = {index: uuid for (index, uuid), begin in starts.items()
                        if now - begin >= IDLE_SECONDS}
            if now >= next_log:
                event("gpu_wait_snapshot", idle=sorted(idle), eligible=sorted(eligible),
                      four_idle_seconds=round(elapsed, 3), query_seconds=round(now - started, 3),
                      query_error=error)
                next_log = now + 30
            if len(eligible) >= required:
                result = ready(eligible)
                if result is not None:
                    return result
                starts.clear()
            time.sleep(max(0, POLL_SECONDS - (time.monotonic() - started)))


def reserve(stack, repo, config, eligible):
    import fcntl

    lock_dir = repo / ".cache/gpu_idle_wait_locks"
    lock_dir.mkdir(parents=True, exist_ok=True)
    host = re.sub(r"[^A-Za-z0-9_.-]", "_", socket.gethostname())
    with ExitStack() as attempt:
        assigned, descriptors = {}, []
        for index, uuid in sorted(eligible.items()):
            with ExitStack() as card:
                stream = card.enter_context((lock_dir / f"{host}_{uuid}.lock").open("a"))
                try:
                    fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
                except BlockingIOError:
                    continue
                attempt.enter_context(card.pop_all())
                assigned[index] = uuid
                descriptors.append(stream.fileno())
            if len(assigned) == world_size(config):
                break
        if len(assigned) != world_size(config):
            event("gpu_reservation_retry", reason="cooperative GPU locks unavailable")
            return None
        try:
            current, mapping = idle_snapshot(config, config["gpu_pool"])
        except QUERY_ERRORS as exc:
            event("gpu_reservation_retry", reason=str(exc))
            return None
        if any(current.get(index) != uuid or mapping.get(index) != uuid
               for index, uuid in assigned.items()):
            event("gpu_reservation_retry", reason="GPU occupancy changed before launch")
            return None
        stack.enter_context(attempt.pop_all())
        return assigned, descriptors


def check_stage(config):
    assigned = selected_gpus(config)
    current, _ = idle_snapshot(config, config["gpu_pool"])
    busy = [index for index, uuid in assigned.items() if current.get(index) != uuid]
    if busy:
        raise RuntimeError(f"Selected GPUs are busy or unavailable: {busy}")
