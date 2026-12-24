"""Atomic reservations for the shared SHCDE installation on this Windows host."""
from contextlib import contextmanager
import ctypes
import json
import msvcrt
import os
from pathlib import Path
import time
import uuid


def owner_dead(pid):
    # Access denied or uncertain state must never release the installation.
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.restype = ctypes.c_void_p
    handle = kernel.OpenProcess(0x00100000, False, pid)  # SYNCHRONIZE
    if not handle:
        return ctypes.get_last_error() == 87
    try:
        return kernel.WaitForSingleObject(ctypes.c_void_p(handle), 0) == 0
    finally:
        kernel.CloseHandle(ctypes.c_void_p(handle))


class Queue:
    def __init__(self, path, clock=time.time):
        self.path = Path(path)
        self.clock = clock

    @contextmanager
    def transaction(self):
        self.path.parent.mkdir(parents=True, exist_ok=True)
        with self.path.with_suffix(".lock").open("a+b") as lock:
            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
            try:
                jobs = json.loads(self.path.read_text("utf-8")) if self.path.exists() else []
                original = json.dumps(jobs)
                for item in jobs:
                    if item["state"] == "running" and owner_dead(item["pid"]):
                        item.update(state="recovery", detail="Runner exited without confirming restoration")
                    if item["state"] == "waiting" and item["expires"] < self.clock():
                        item["state"] = "expired"
                yield jobs
                if original == json.dumps(jobs):
                    return
                temp = self.path.with_suffix(".pending")
                with temp.open("w", encoding="utf-8") as f:
                    json.dump(jobs, f, ensure_ascii=False, indent=2)
                    f.flush()
                    os.fsync(f.fileno())
                for attempt in range(20):
                    try:
                        os.replace(temp, self.path)
                        break
                    except PermissionError:
                        if attempt == 19:
                            raise
                        time.sleep(.05)
            finally:
                lock.seek(0)
                msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)

    def submit(self, names, detached, directory, paired=False, request_hash=None):
        with self.transaction() as jobs:
            job = dict(id=uuid.uuid4().hex, tests=names, detached=detached,
                       owner=os.environ.get("CODEX_THREAD_ID") or f"submitter-{os.getpid()}",
                       state="waiting", created=self.clock(), expires=self.clock()+120,
                       evidence=str(directory), completed=0, cancel=False, request_hash=request_hash,
                       resources=["host","client"] if paired else ["host"])
            jobs.append(job)
            return job["id"]

    def get(self, key=None):
        with self.transaction() as jobs:
            active = [j for j in jobs if j["state"] in ("waiting","running","recovery")]
            if not key:
                return active
            job = self.find(jobs, key)
            return dict(job, position=active.index(job)+1 if job in active else None)

    @staticmethod
    def find(jobs, key):
        for job in jobs:
            if job["id"] == key:
                return job
        raise ValueError(f"Unknown job {key}")

    def claim(self, key):
        with self.transaction() as jobs:
            job = self.find(jobs, key)
            if job["state"] != "waiting":
                raise ValueError(f"Cannot claim {key}: {job['state']}")
            job["expires"] = self.clock()+120
            if any(j["state"] in ("running", "recovery") for j in jobs):
                return False
            if next(j for j in jobs if j["state"] == "waiting") is not job:
                return False
            job.update(state="running", pid=os.getpid(), started=self.clock())
            return True

    def cancel(self, key):
        with self.transaction() as jobs:
            job = self.find(jobs, key)
            if job["state"] == "waiting":
                job["state"] = "cancelled"
            elif job["state"] == "running":
                job["cancel"] = True
            return job

    def confirm_restored(self, key, proof):
        with self.transaction() as jobs:
            job = self.find(jobs, key)
            if job["state"] != "recovery":
                raise ValueError("No outstanding recovery")
            job.update(state="failed", recovery_proof=proof, restored=True, finished=self.clock())
            return job

    def update(self, key, **values):
        with self.transaction() as jobs:
            job = self.find(jobs, key)
            if job["state"] != "running" or job["pid"] != os.getpid():
                raise ValueError("Reservation no longer owned")
            job.update(values)
