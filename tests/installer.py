# SPDX-License-Identifier: BSD-3-Clause
"""Isolated MSI smoke test. No production shell association or Start menu shortcut."""
import msilib as m
import os
from pathlib import Path
import sys
import subprocess
import hashlib
import shutil
import tempfile
import uuid
import winreg


def run(db, sql, fields=()):
    view = db.OpenView(sql)
    record = m.CreateRecord(len(fields))
    for i, text in enumerate(fields, 1):
        record.SetString(i, text)
    view.Execute(record if fields else None)
    return view


def rows(db, sql):
    q = run(db, sql)
    while record := q.Fetch():
        yield [record.GetString(i+1) for i in range(record.GetFieldCount())]


def checksum(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def value(name):
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, name) as key:
        return winreg.QueryValueEx(key, "")[0]


def test(flavor):
    src = Path("dist") / f"ONPX-GUI-0.1.0-alpha-{flavor.upper()}-x64.msi"
    assert checksum(src) == src.with_suffix(".sha256").read_text().split()[0]
    with tempfile.TemporaryDirectory(prefix="onpx-setup-") as temp:
        root = Path(temp)
        path = root / "check.msi"
        shutil.copyfile(src,path)
        db = m.OpenDatabase(str(path), m.MSIDBOPEN_TRANSACT)
        assert list(rows(db, "SELECT `Control` FROM `Control` WHERE `Dialog_`='LicenseDlg' AND `Property`='ACCEPT'")) == [["Accept"]]
        props = dict(rows(db, "SELECT `Property`,`Value` FROM `Property`"))
        assert props["Manufacturer"] == "cldev602" and props["ProductVersion"] == "0.1.0"
        assert "SHELLMENU" not in props
        assert ["SpawnDialog","NoticesDlg"] in list(rows(db,"SELECT `Event`,`Argument` FROM `ControlEvent`"))
        # The CPython _msi Record.GetString buffer cannot hold the full RTF.
        details = subprocess.check_output(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
            """$ErrorActionPreference='Stop';$inst=New-Object -ComObject WindowsInstaller.Installer
            $db=$inst.OpenDatabase($env:ONPX_TEST_MSI,0)
            $q=$db.OpenView("SELECT ``Text`` FROM ``Control`` WHERE ``Control``='Terms'")
            $q.Execute();$q.Fetch().StringData(1)"""],
            env=dict(os.environ, ONPX_TEST_MSI=str(src.resolve())),text=True)
        assert "cldev602 and ONPX contributors" in details and "Redistribution and use" in details
        assert "Independent JPEG Group" in next(rows(db,"SELECT `Text` FROM `Control` WHERE `Control`='Credit'"))[0]
        assert "portable demo" not in details and "~~~" not in details and "## " not in details
        if flavor == "gpu":
            assert "NVIDIA CUDA Toolkit" in details
        else:
            assert "NVIDIA" not in details
        # Same embedded cabinet, actions, file tree and command lines. Isolate every registry entry.
        key = "Software\\ONPX-Test-"+uuid.uuid4().hex
        for name, sub in list(rows(db, "SELECT `Registry`,`Key` FROM `Registry`")):
            run(db, "UPDATE `Registry` SET `Key`=? WHERE `Registry`=?", [key+"\\"+sub,name])
        run(db, "UPDATE `RegLocator` SET `Key`=?", [key])
        run(db, "UPDATE `Shortcut` SET `Directory_`='APPDIR'")
        # Windows Installer reference-counts ComponentId across all clients.
        # Never claim already installed production components for this test product.
        for (component,) in list(rows(db, "SELECT `Component` FROM `Component`")):
            run(db, "UPDATE `Component` SET `ComponentId`=? WHERE `Component`=?", [m.gen_uuid(),component])
        # Give Windows Installer the same isolated default location on install and uninstall.
        app_name = "ONPXTest-" + uuid.uuid4().hex
        run(db, "UPDATE `Directory` SET `DefaultDir`=? WHERE `Directory`='APPDIR'", ["TESTAPP|" + app_name])
        for prop in ["ProductCode","UpgradeCode"]:
            run(db, "UPDATE `Property` SET `Value`=? WHERE `Property`=?", [m.gen_uuid(),prop])
        run(db,"UPDATE `Property` SET `Value`='ONPX GUI temporary check' WHERE `Property`='ProductName'")
        db.Commit()
        del db
        app = Path(os.environ["LOCALAPPDATA"]) / "Programs" / app_name
        assert not app.exists()
        def install(action, name, *opts):
            log = Path("build", flavor+"-"+name+".log").resolve()
            p = subprocess.run(["msiexec.exe",action,str(path),"/qn","/norestart","/l*v",log,*opts],
                               creationflags=subprocess.CREATE_NO_WINDOW, timeout=300)
            print(name,p.returncode,flush=True)
            return p.returncode

        rc = install("/i","decline")
        assert rc == 1603 and not (app/"ONPX.exe").exists()
        log = Path("build",flavor+"-decline.log").read_bytes()
        assert "Accept the ONPX license" in log.decode("utf-16" if log.startswith(b"\xff\xfe") else "mbcs", errors="replace")
        rc = install("/i","install","ACCEPT=1","SHELLMENU=1")
        assert rc == 0, rc
        try:
            payload = Path("build")/flavor
            files = [f for f in payload.rglob("*") if f.is_file()]
            for file in files:
                assert checksum(file) == checksum(app / file.relative_to(payload)),file
            assert (app/"ONPX.lnk").exists()
            info = (app/"notices/ONPX-README.txt").read_text("utf8")
            assert "ONPX GUI 0.1.0-alpha" in info and "cldev602" in info and ".bat" not in info
            if flavor == "gpu":
                gpu_terms = (app/"notices/GPU-TERMS.txt").read_text("utf8")
                assert "portable demo" not in gpu_terms and "bin/" not in gpu_terms
                for reference in ("engine/onpx-fit.exe","engine/cublas64_13.dll","engine/cublasLt64_13.dll",
                                  "notices/licenses/NVIDIA/EULA.txt","notices/licenses/NVIDIA/LICENSE"):
                    assert reference in gpu_terms and (app/reference).is_file()
            classes = key+r"\Software\Classes"
            assert value(classes+r"\.onpx")=="ONPX.Image"
            for tail, expected in [(r"\ONPX.Image\shell\open\command",'"%1"'),
                                   (r"\Directory\shell\ONPX.Convert\command",'--convert "%1"'),
                                   (r"\SystemFileAssociations\.webp\shell\ONPX.Convert\command",'--convert "%1"')]:
                assert value(classes+tail).lower() == ('"'+str(app/"ONPX.exe")+'" '+expected).lower(),value(classes+tail)
            print("Installed files match:",len(files), "shell commands and shortcut OK",flush=True)
            subprocess.run(["pwsh.exe","-NoProfile","-NonInteractive","-File","tests/shell.ps1",
                            "-App",app/"ONPX.exe"],check=True,timeout=55)
            original=Path("build/fixtures/demo.onpx").resolve()
            subprocess.run([app/"engine/onpx.exe", "verify", original,original.with_name("photo.png")],check=True)
        finally:
            assert install("/x","remove")==0
        assert not (app/"ONPX.exe").exists()
        try:
            value(classes+r"\.onpx")
            raise RuntimeError("Association not removed")
        except FileNotFoundError:
            pass
        assert install("/i","no-menus","ACCEPT=1","HANDLER=Test.OtherViewer")==0
        try:
            for suffix in (r"\.onpx",r"\Directory\shell\ONPX.Convert\command"):
                try:
                    value(classes+suffix)
                    raise RuntimeError("Unexpected default or shortcut: "+suffix)
                except FileNotFoundError:
                    pass
            assert value(classes+r"\ONPX.Image\shell\open\command")
        finally:
            assert install("/x","remove-no-menus")==0
        assert not app.exists(), "Temporary install directory was left behind"
        print("PASS: optional menus, default handler protection and removal")

if __name__=="__main__":
    test(sys.argv[1])
