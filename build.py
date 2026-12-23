# SPDX-License-Identifier: BSD-3-Clause
"""Offline Windows GUI build from checked ONPX 0.1.0-alpha release files."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import zipfile
from installer.notices import prepare_notices

ROOT = Path(__file__).resolve().parent
BUILD = ROOT / "build"
PINS = {
    "gpu": ("Portable-Windows-x64", "7f81dd06c3c5603142cff659d9bd9b2c799f47a4f87cc3b3ad71cbac3284398c"),
}
FRAMEWORK = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319"


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def compiler():
    sdk = subprocess.check_output(["dotnet", "--list-sdks"], text=True).splitlines()
    ver, where = sdk[-1].split(" [", 1)
    csc = Path(where[:-1]) / ver / "Roslyn/bincore/csc.dll"
    return ["dotnet", csc, "/nologo", "/langversion:latest", "/utf8output", "/optimize+",
            "/deterministic", "/platform:x64", "/nostdlib+", "/noconfig", "/warnaserror+",
            "/pathmap:" + str(ROOT) + "=/src/onpx-gui"]


def references():
    for name in ("mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms",
                 "System.Xaml", "System.Xml", "WPF/WindowsBase", "WPF/PresentationCore", "WPF/PresentationFramework"):
        yield "/r:" + str(FRAMEWORK / (name + ".dll"))


def prepare(flavor, archives):
    directory = BUILD / flavor
    binaries = directory / "engine"
    notices = directory / "notices"
    binaries.mkdir(exist_ok=True, parents=True)
    notices.mkdir(exist_ok=True)
    suffix, sha = PINS[flavor]
    src = archives / ("ONPX-0.1.0-alpha-" + suffix + ".zip")
    if digest(src) != sha:
        raise ValueError("Unexpected ONPX release hash: " + str(src))
    tools = {"onpx.exe", "onpx-import.exe"}
    if flavor == "gpu":
        tools.update(["onpx-fit.exe", "cublas64_13.dll", "cublasLt64_13.dll"])
    expected = {"ONPX.exe", "notices/ONPX-GUI-LICENSE.txt"}
    with zipfile.ZipFile(src) as z:
        for name in z.namelist():
            if name.endswith("/"):
                continue
            rel = name.removeprefix(src.stem + "/").removeprefix("bin/")
            if rel in tools:
                target = binaries / rel
            elif rel in ("LICENSE", "THIRD_PARTY_NOTICES.md", "GPU-TERMS.txt", "README.txt") or rel.startswith("licenses/"):
                target = notices / ("ONPX-README.txt" if rel == "README.txt" else rel)
            else:
                continue
            target.parent.mkdir(parents=True, exist_ok=True)
            with z.open(name) as f, target.open("wb") as out:
                shutil.copyfileobj(f, out, 1024 * 1024)
            expected.add(target.relative_to(directory).as_posix())
    shutil.copyfile("LICENSE", notices / "ONPX-GUI-LICENSE.txt")
    if not (notices / "THIRD_PARTY_NOTICES.md").exists() or not (notices / "LICENSE").exists():
        raise ValueError("Missing notices")
    pins = BUILD / (flavor + "-pins.cs")
    rows = ['{"' + n + '","' + digest(binaries / n) + '"}' for n in sorted(tools)]
    pins.write_text('using System.Collections.Generic; static class Pins { internal static readonly '
                    'Dictionary<string,string> Digests=new Dictionary<string,string>{' + ",".join(rows) + '}; }')
    prepare_notices(notices, flavor)
    return expected


def compile_app(flavor, testing=False):
    folder = BUILD / flavor
    if not (BUILD / "icon.exe").exists() or Path("installer/Icon.cs").stat().st_mtime > (BUILD / "icon.exe").stat().st_mtime:
        subprocess.run([*compiler(), *references(), "/target:exe", "/out:build/icon.exe", "installer/Icon.cs"], check=True)
    subprocess.run([BUILD / "icon.exe", "build/onpx.ico"], check=True)
    args = [*compiler(), *references(), "/win32icon:build/onpx.ico", "/win32manifest:src/app.manifest",
            "/resource:src/Main.xaml,Main.xaml", *sorted(Path("src").glob("*.cs")), BUILD / (flavor + "-pins.cs")]
    if testing:
        args += ["/target:exe", "/out:" + str(folder / "test.exe"), "/main:Onpx.Tests", "tests/Tests.cs"]
    else:
        args += ["/target:winexe", "/out:" + str(folder / "ONPX.exe")]
    subprocess.run(args, check=True)


if __name__ == "__main__":
    os.chdir(ROOT)
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("flavor", choices=PINS)
    cli.add_argument("--archives", type=Path, required=True)
    cli.add_argument("--test", action="store_true")
    cli.add_argument("--msi", action="store_true")
    opts = cli.parse_args()
    inventory = prepare(opts.flavor, opts.archives)
    compile_app(opts.flavor)
    folder = BUILD / opts.flavor
    if opts.test:
        compile_app(opts.flavor, True)
        try:
            subprocess.run([folder / "test.exe"], check=True, timeout=240)
        finally:
            (folder / "test.exe").unlink(missing_ok=True)
    actual = {p.relative_to(folder).as_posix() for p in folder.rglob("*") if p.is_file()}
    if actual != inventory:
        raise ValueError("Unexpected distribution files: " + str(actual ^ inventory))
    print(opts.flavor, "GUI ready:",len(actual),"files")
    if opts.msi:
        from installer.package import package
        package(folder, opts.flavor)
