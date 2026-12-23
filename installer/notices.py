# SPDX-License-Identifier: BSD-3-Clause
"""Generate GUI-specific notices and native, offline Windows Installer license pages."""
from pathlib import Path
import re

PUBLISHER = "cldev602"
VERSION = "0.1.0"
RELEASE = VERSION + "-alpha"
IJG = "This software is based in part on the work of the Independent JPEG Group."
GPU_RULES = """Use the bundled CUDA components only through ONPX on systems with NVIDIA GPUs.
NVIDIA and its licensors retain their rights. Do not redistribute these components separately,
apply the GUI license to them, remove notices or bypass protections. Do not reverse engineer,
decompile or disassemble them except where mandatory law permits. Any redistribution must
comply with the NVIDIA terms. Read the full NVIDIA agreement under Third-party licenses."""
RUNTIME = """The native tools contain statically linked Microsoft C/C++ runtime code.
Microsoft and its licensors retain their rights. Use that code only as part of these
programs. No standalone runtime installer or system DLL is supplied."""


def read(path):
    return path.read_text(encoding="utf-8-sig")


def prepare_notices(folder, flavor):
    # The pinned ZIP targets command-line users. Keep the upstream licenses byte-for-byte.
    gpu = flavor == "gpu"
    help_text = f"""ONPX GUI {RELEASE} ({flavor.upper()}) by {PUBLISHER}

Open ONPX from the Start menu. Open a single image to view it, or drop a
folder into Convert to save copies beside your originals. Larger ONPX
outputs are skipped by default. Exporting PNG uses the CPU.
Only open trusted images. Check metadata before sharing exported images.

ONPX GUI uses the BSD 3-Clause license in ONPX-GUI-LICENSE.txt.
The bundled ONPX 0.1.0-alpha codec has its own notice in LICENSE.
Third-party terms are in THIRD_PARTY_NOTICES.md and licenses/.
Keep these notices with any distribution.

{IJG}

{RUNTIME}
"""
    if gpu:
        help_text += "\nRead GPU-TERMS.txt and licenses/NVIDIA/ before using the GPU encoder.\n"
        terms = folder / "GPU-TERMS.txt"
        text = read(terms).replace("ONPX portable demo", "ONPX GUI (GPU)")
        text = text.replace("bin/", "engine/").replace("licenses/", "notices/licenses/")
        text = text.replace("Keep this file and notices/licenses/\nwith the application.",
                            "Keep the notices folder with the application.")
        text = text.replace("See THIRD_PARTY_NOTICES.md", "See notices/THIRD_PARTY_NOTICES.md")
        text = text.replace("covered by LICENSE", "covered by notices/LICENSE")
        text = text.replace("The Windows executables contain", "The native codec tools contain")
        terms.write_text(text, encoding="utf8")
    (folder / "ONPX-README.txt").write_text(help_text, encoding="utf8")
    credits = folder / "THIRD_PARTY_NOTICES.md"
    text = read(credits).replace("Binary ZIPs also include", "The installer also includes")
    text = text.replace("This GPU demo", "The GPU edition").replace("The optional onpx-import.exe", "The bundled engine/onpx-import.exe")
    credits.write_text(text, encoding="utf8")


def plain(text):
    # Strip presentation syntax only from the preview. The installed source files stay intact.
    text = re.sub(r"(?m)^#{1,6} +|^~~~$|^___+$|^===+$", "", text)
    return re.sub(r"\[([^\]\n]+)\]\(([^)\n]+)\)", r"\1 (\2)", text)


def rtf(text):
    """RTF uses signed UTF-16 code units. MSI string tables need only store ASCII."""
    body = []
    for char in text:
        if char in "\\{}":
            body.append("\\" + char)
        elif char == "\n":
            body.append("\\par\n")
        elif char == "\t":
            body.append("\\tab ")
        elif ord(char) < 128:
            body.append(char)
        else:
            data = char.encode("utf-16-le")
            for i in range(0, len(data), 2):
                body.append("\\u%d?" % int.from_bytes(data[i:i+2], "little", signed=True))
    return r"{\rtf1\ansi\uc1\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs18 " + "".join(body) + "}"


def agreement(folder, gpu):
    parts = []
    if gpu:
        parts.append("NVIDIA CUDA Toolkit 13.1.0 - GPU edition\n\n" + GPU_RULES.replace("\n", " "))
    parts.append("ONPX GUI - BSD 3-Clause License\n\n" + read(folder / "ONPX-GUI-LICENSE.txt").strip())
    return rtf("\n\n".join(parts))


def pages(folder, gpu):
    yield "ONPX codec", "ONPX 0.1.0-alpha - BSD 3-Clause License\n\n" + read(folder / "LICENSE")
    if gpu:
        yield "GPU runtime", read(folder / "GPU-TERMS.txt")
        eula = read(folder / "licenses/NVIDIA/EULA.txt")
        if read(folder / "licenses/NVIDIA/LICENSE") != eula:
            raise ValueError("Review changed NVIDIA terms")
        # Stay well under MSI and RichEdit field limits. Split only at line boundaries.
        i = 1
        while eula:
            end = len(eula) if len(eula) <= 20000 else eula.rindex("\n", 0, 20000) + 1
            yield f"NVIDIA EULA {i}", eula[:end]
            eula = eula[end:]
            i += 1
    yield "Notices", plain(read(folder / "THIRD_PARTY_NOTICES.md"))
    yield "Microsoft runtime", RUNTIME
    for lib in sorted((folder / "licenses/input").iterdir()):
        name = lib.name.rsplit("-", 1)[0]
        main, attribution = [], []
        for path in sorted(lib.rglob("*")):
            if not path.is_file():
                continue
            part = path.relative_to(lib).as_posix()
            items = attribution if part in {"COPYRIGHTS.txt","THANKS.md","AUTHORS"} else main
            contents = read(path)
            items.append(part + "\n\n" + (plain(contents) if path.suffix == ".md" else contents))
        yield name, "\n\n".join(main)
        if attribution:
            yield name + " credits", "\n\n".join(attribution)
    rust = folder / "licenses/rust"
    yield "Rust runtime", "\n\n".join(read(rust / f) for f in ["MIT.txt", "Apache-2.0.txt", "LLVM-exception.txt"])


def license_browser(db, folder, gpu):
    import msilib as m
    prop = "LicensePage"
    m.add_data(db, "Property", [(prop, "Page0")])
    view = m.Dialog(db, "NoticesDlg", 50, 50, 480, 325, 3, "ONPX GUI - Third-party licenses",
                    "Library", "Back", "Back")
    view.text("Heading", 14, 10, 450, 22, 3, r"{\Heading}Third-party licenses")
    view.text("Location", 15, 36, 450, 24, 3,
              "Select a component to read its terms. The notices folder also includes the original license files, alternative licenses and toolchain credits.")
    view.control("Library", "ListBox", 15, 64, 116, 211, 3 | 65536, prop, None, "Back", None)
    for i, (name, contents) in enumerate(pages(folder, gpu)):
        key = "Page" + str(i)
        m.add_data(db, "ListBox", [(prop, i + 1, key, name)])
        value = rtf(contents)
        if len(value) >= 30000:
            raise ValueError("Split long license page: " + name)
        page = view.control(key, "ScrollableText", 139, 64, 326, 211, 7 if i == 0 else 6, None, value, None, None)
        page.condition("Show", f'{prop} = "{key}"')
        page.condition("Hide", f'{prop} <> "{key}"')
    view.line("Line", 0, 285, 480, 1)
    view.pushbutton("Back", 363, 293, 102, 22, 3, "&Back to setup", "Library").event("EndDialog", "Return")
