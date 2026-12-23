# ONPX GUI

ONPX GUI 0.1.0-alpha by **cldev602** is a Windows x64 viewer and batch converter built on the ONPX 0.1.0-alpha codec. Viewing, encoding and export run locally. Keep the original images and open only files you trust.

## Windows x64

See [Build and test](#build-and-test) to create `ONPX-GUI-0.1.0-alpha-GPU-x64.msi` using the [ONPX codec](https://github.com/cldev602/onpx-codec).

Standard encoding requires an NVIDIA GPU (compute capability 7.5 or newer) with a compatible driver. No separate CUDA Toolkit installation is needed. Viewing ONPX and exporting PNG run on the CPU, including files created by the old CPU encoder.

Uninstall earlier versions through **Settings > Apps > Installed apps** before installing. Review the BSD license and GPU terms. Select **Third-party licenses** to read component licenses before accepting. Explorer conversion commands are optional and off by default. The installer registers ONPX for the current account and adds a Start menu shortcut.

Target Windows 10 or 11 x64 with .NET Framework 4.8 or later. This alpha is unsigned. Check the MSI against the matching SHA-256 file before installing. If Windows asks how to open an ONPX image, choose **ONPX**. You can change the handler for `.onpx` in **Settings → Apps → Default apps**. Existing Windows user choices take priority.

## View and save one image

Double-click an ONPX file, drop one image on the viewer, or choose **Open folder** in Viewer to browse a directory. **Save ONPX** converts the displayed source image. **Export PNG** restores an ONPX file. Choose a destination in the save dialog. A colliding name gets a number even when saving manually.

| Control | Action |
| --- | --- |
| Ctrl+O / Ctrl+Shift+O | Open files / folder |
| Left / Right, Home / End | Previous / next, first / last |
| G | Show up to seven nearby thumbnails |
| Wheel, + / −, drag | Zoom around the pointer, change magnification, pan |
| 0 / 1 | Fit / actual pixels |
| R / B | Rotate the preview / cycle checkerboard, white and black backgrounds |
| F11 or double-click / Esc | Toggle full screen / return |
| Ctrl+C / Ctrl+S | Copy the decoded image / convert the current file |

Rotation and background changes affect the display only. The viewer applies EXIF orientation but is not a color-managed proofing tool. Clipboard output goes through Windows. Use **Export PNG** for the verified file.

## Convert a folder

1. Drop one or more folders or multiple files onto ONPX. Alternatively use **Convert → Add folder** or a File Explorer conversion command. On Windows 11, check **Show more options** for classic context menu entries.
2. Choose **Images to ONPX**, **ONPX to PNG**, or **Both directions** for mixed inputs. Turn off **Include subfolders** for the top level only.
3. Save beside each original by default, or select **Choose folder** for a shared destination. **Reset** returns to the original folders. **Skip larger ONPX files** is on by default and also applies to **Save ONPX** in Viewer. ONPX checks the complete encoded file size against the input file size in bytes. Only larger ONPX outputs are skipped. PNG restoration is always available. Uncheck the option to retry skipped items.
4. Review the list and click **Convert**. **Stop after current file** preserves completed files. Select a failed row for details and retry pending items. **Open output folder** shows the selected result's folder or the latest one. Double-click a row to view the output or its source.

```text
Pictures/
  art.png
  art.onpx
  album/
    lake.webp
    lake.onpx
    poster.onpx
    poster.png
```

Each input folder is a separate root. Selecting a shared custom destination merges the relative trees. Existing names get suffixes such as `art (2).onpx`. Folder scans skip directory links and nested **ONPX Output** folders. An explicitly selected output folder can itself be used as a new input. Rescanning the current queue excludes its completed outputs. Choose **Clear** to start a new queue. When reopening a mixed folder, select a single direction to avoid converting both the originals and the results. Clearing or removing items leaves all files in place.

## What is preserved

- Still RGB/RGBA PNG (8/16-bit), WebP, JPEG including grayscale JPEG, and AVIF are supported by the importer. The viewer may display PNG variants the encoder cannot convert. No animation or CMYK JPEG conversion.
- The codec checks imported samples and supported metadata in memory. A PNG is written only on explicit export or restoration. Temporary outputs are published by a same-directory rename after validation.
- ONPX preserves imported pixels including transparency. It cannot undo earlier lossy compression. JPEG, WebP and AVIF can grow significantly. The **Skipped** status means no output was saved. **Larger** means the larger file was saved by request. AVIF conversion can differ across decoders.
- The codec keeps supported RGB ICC, EXIF and PNG text up to 16 MiB combined. Review sensitive metadata before sharing. Original compressed file bytes and all ancillary data cannot be recovered.
- Maximum 8,192 pixels per side and 16,777,216 pixels total. Keep Windows paths short. Use writable, unlinked output directories.

## Build and test

Build on Windows x64 using Python 3.12 with the Windows `msilib` module, a .NET 8 SDK for Roslyn, and Windows .NET Framework 4.8. No external installer compiler is required. Supply the [ONPX 0.1.0-alpha Portable Windows x64 ZIP](https://github.com/cldev602/onpx-codec/blob/main/docs/licensing.md#recheck-locally). The build verifies its pinned SHA-256 before extracting the engine and notices. If rebuilding the codec locally, review its contents and pin the new archive hash in `build.py`.

```powershell
python -B build.py gpu --archives C:\path\to\archives --msi
```

For tests, first build the GUI above. Install Pillow with AVIF support, NumPy and imagecodecs. The shell test uses PowerShell 7. Windows Installer tests display a temporary license dialog and install then remove a separately identified copy with isolated registry keys.

```powershell
python -B tests/fixtures.py
python -B build.py gpu --archives C:\path\to\archives --test --msi
python -B tests/license_dialog.py gpu
python -B tests/installer.py gpu
```

## License

Original GUI code uses the [BSD 3-Clause License](LICENSE). This software is based in part on the work of the Independent JPEG Group. Each installer includes the ONPX license and third-party texts under `notices`. Select the information button, then **Open licenses** to open that directory. The bundled codec retains its original copyright notice. The GPU edition includes separate [NVIDIA runtime terms](https://docs.nvidia.com/cuda/archive/13.1.0/eula/index.html). Keep all applicable notices with distributions.
