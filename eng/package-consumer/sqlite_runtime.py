"""Build the oldest supported SQLite library from its published source.

Why Python: packages are consumed outside the repository's MSBuild graph; a .NET helper inside the repository would
inherit its build properties and central package versions.
"""

import hashlib
import io
import platform
import shutil
import urllib.request
import zipfile
from pathlib import Path

from dotnet_workspace import run

# WHY: 3.46.1 is the oldest SQLite the provider supports; building it checks that the packages run on it.
SOURCE_URL = "https://www.sqlite.org/2024/sqlite-amalgamation-3460100.zip"
SOURCE_SHA3_256 = "186a1baa476b6d546de155160ca6d30ff7b7e6ee375f0bb6445e1a3d180a7dad"

# The library file and the compiler switches of each platform the check runs on.
BUILDS = {
    ("Darwin", "arm64"): ("libe_sqlite3.dylib", ("-dynamiclib",)),
    ("Linux", "x86_64"): ("libe_sqlite3.so", ("-shared", "-fPIC")),
}


def read_amalgamation(source_archive: Path | None) -> bytes:
    """Return the verified C source of SQLite 3.46.1 from the local archive, or else from the published one."""
    archive_file = source_archive
    if archive_file is None:
        with urllib.request.urlopen(SOURCE_URL, timeout=60) as response:
            archive_file = io.BytesIO(response.read())

    with zipfile.ZipFile(archive_file) as archive:
        code = archive.read("sqlite-amalgamation-3460100/sqlite3.c")

    if hashlib.sha3_256(code).hexdigest() != SOURCE_SHA3_256:
        raise ValueError("The SQLite amalgamation differs from the 3.46.1 published source hash.")

    return code


def build_sqlite_lower_bound(root: Path, source_archive: Path | None) -> Path:
    """Build the native SQLite 3.46.1 library from its verified published source and return the library path."""
    build = BUILDS.get((platform.system(), platform.machine()))
    if build is None:
        raise ValueError("The SQLite 3.46.1 check runs on macOS ARM64 and Linux x64.")

    compiler = shutil.which("clang") or shutil.which("gcc")
    if compiler is None:
        raise ValueError("The SQLite 3.46.1 check needs clang or gcc.")

    code = read_amalgamation(source_archive)
    source = root / "sqlite3.c"
    library, switches = build
    runtime = root / library
    source.write_bytes(code)
    features = ("-DSQLITE_ENABLE_COLUMN_METADATA", "-DSQLITE_ENABLE_FTS5", "-DSQLITE_ENABLE_RTREE")
    run([compiler, *switches, "-O2", *features, "-o", str(runtime), str(source), "-lm", "-lpthread"], root)

    return runtime
