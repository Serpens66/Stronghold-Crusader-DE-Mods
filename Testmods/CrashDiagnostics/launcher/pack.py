"""Package the diagnostic mod and Linux starter without losing the executable bit."""
import hashlib
import base64
import io
import os
import pathlib
import stat
import sys
import tarfile
import tempfile
import zipfile


def package(stage: pathlib.Path, launcher: pathlib.Path, destination: pathlib.Path):
    binary = launcher.read_bytes()
    if binary[:6] != b"\x7fELF\x02\x01" or binary[18:20] != b"\x3e\x00":
        raise ValueError("Expected a little-endian Linux x86-64 ELF launcher")
    expected = {launcher.name: (0o755, hashlib.sha256(binary).digest())}
    fd, temp = tempfile.mkstemp(dir=destination.parent, suffix=".tar.gz")
    os.close(fd)
    try:
        with tarfile.open(temp, "w:gz", compresslevel=6) as archive:
            member = tarfile.TarInfo(launcher.name)
            member.mode, member.size = 0o755, len(binary)
            archive.addfile(member, io.BytesIO(binary))
            for path in [stage / "Startanleitung.txt"]:
                if not path.is_file() or path.is_symlink():
                    continue
                name = path.relative_to(stage).as_posix()
                member = archive.gettarinfo(str(path), name)
                member.mode = 0o644
                with path.open("rb") as file:
                    digest = hashlib.file_digest(file, "sha256").digest()
                    file.seek(0)
                    archive.addfile(member, file)
                expected[name] = (member.mode, digest)
        with tarfile.open(temp, "r:gz") as archive:
            seen = {}
            for member in archive:
                with archive.extractfile(member) as file:
                    seen[member.name] = (stat.S_IMODE(member.mode), hashlib.file_digest(file, "sha256").digest())
            if seen != expected:
                raise ValueError("Diagnostic archive verification failed")
        os.replace(temp, destination)
    finally:
        pathlib.Path(temp).unlink(missing_ok=True)


def generate_payload(stage: pathlib.Path, destination: pathlib.Path):
    """Keep the installer and its DLLs inseparable, including after extraction."""
    data = io.BytesIO()
    with zipfile.ZipFile(data, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for name in ("CrashDiagnostics.dll", "CrashDiagnostics.Native.dll", "info.json"):
            archive.write(stage / name, name)
    encoded = base64.b64encode(data.getvalue()).decode("ascii")
    destination.write_text(
        'package main\n\nfunc init() { diagnosticPayload = "' + encoded + '" }\n',
        encoding="ascii",
    )


if __name__ == "__main__":
    if sys.argv[1] == "payload":
        generate_payload(*map(pathlib.Path, sys.argv[2:]))
    else:
        package(*map(pathlib.Path, sys.argv[1:]))
