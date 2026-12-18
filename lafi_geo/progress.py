"""One main-process tqdm display, including readable redirected logs."""
from __future__ import annotations

import os
from pathlib import Path
import sys
import threading

from tqdm import tqdm


class LogTqdm(tqdm):
    @staticmethod
    def status_printer(file):
        def display(message):
            file.write(str(message).replace("\r", "") + "\n")
            file.flush()
        return display


def progress(*, total, desc, initial=0, enabled=True, unit="sample", file=None):
    stream = file or sys.stderr
    interactive = stream.isatty()
    cls = tqdm if interactive else LogTqdm
    return cls(total=total, initial=initial, desc=desc, unit=unit, file=stream,
        disable=not enabled or int(os.environ.get("RANK", "0")) != 0,
        mininterval=2 if interactive else 30, maxinterval=60, miniters=1,
        dynamic_ncols=interactive, ncols=None if interactive else 140, ascii=not interactive,
        bar_format="{desc}: {percentage:3.0f}% |{bar:15}| {n_fmt}/{total_fmt} "
                   "[{elapsed}<{remaining}, {rate_fmt}{postfix}]")


def completed_count(folder, identifiers):
    """Only atomic final part files count; unrelated and temporary files do not."""
    folder = Path(folder)
    return sum(p.stem in identifiers for p in folder.glob("*.json") if p.is_file())


class PredictionProgress:
    """Observe all rank outputs without adding collectives to uneven generation.

    Files are shared on the single server. Each rank writes a final part only
    after generation completes. Rank 0 keeps observing even after its own shard
    finishes, so its speed is never mistaken for the whole job's speed.
    """
    def __init__(self, folder, identifiers, desc, enabled, interval=2):
        self.folder, self.identifiers = Path(folder), set(identifiers)
        self.desc, self.enabled, self.interval = desc, enabled, interval
        self.stop = threading.Event()
        self.error = None

    def __enter__(self):
        if self.enabled:
            initial = completed_count(self.folder, self.identifiers)
            self.bar = progress(total=len(self.identifiers), initial=initial, desc=self.desc)
            self.thread = threading.Thread(target=self._watch, daemon=True)
            self.thread.start()
        return self

    def refresh(self):
        count = completed_count(self.folder, self.identifiers)
        if count < self.bar.n:
            raise RuntimeError("Completed prediction files disappeared")
        self.bar.update(count - self.bar.n)

    def _watch(self):
        try:
            while not self.stop.wait(self.interval):
                self.refresh()
        except BaseException as exc:
            self.error = exc

    def __exit__(self, kind, value, traceback):
        if self.enabled:
            self.stop.set()
            self.thread.join()
            try:
                self.refresh()
            finally:
                self.bar.close()
            if self.error is not None and kind is None:
                raise self.error
