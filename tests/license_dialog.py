# SPDX-License-Identifier: BSD-3-Clause
"""Run only the native MSI license dialog. Never execute the install sequence."""
import ctypes as c
from ctypes import wintypes as w
from pathlib import Path
import os
import sys
import threading
import time

u = c.WinDLL("user32")
msi = c.WinDLL("msi")
H = w.HWND
wndproc = c.WINFUNCTYPE(w.BOOL,H,w.LPARAM)
u.EnumWindows.argtypes = [wndproc,w.LPARAM]
u.EnumChildWindows.argtypes = [H,wndproc,w.LPARAM]
u.SendMessageW.argtypes = [H,w.UINT,w.WPARAM,w.LPARAM]
u.GetWindowTextW.argtypes = [H,w.LPWSTR,c.c_int]
u.GetWindowThreadProcessId.argtypes = [H,c.POINTER(w.DWORD)]
u.GetClassNameW.argtypes = [H,w.LPWSTR,c.c_int]
u.IsWindowEnabled.argtypes = u.IsWindowVisible.argtypes = [H]
u.ShowWindow.argtypes = [H,c.c_int]
u.PostMessageW.argtypes = [H,w.UINT,w.WPARAM,w.LPARAM]
result=[]

def text(hwnd, fn=u.GetWindowTextW):
    s=c.create_unicode_buffer(512)
    fn(hwnd,s,len(s))
    return s.value.replace("&","")

def controls(dialog):
    items=[]
    def child(h,_):
        items.append((h,text(h),text(h,u.GetClassNameW)))
        return True
    u.EnumChildWindows(dialog,wndproc(child),0)
    return items

def window(title):
    found=[]
    def find(h,_):
        pid=w.DWORD()
        u.GetWindowThreadProcessId(h,c.byref(pid))
        if pid.value==os.getpid() and title in text(h) and u.IsWindowVisible(h):
            found.append(h)
        return True
    for _ in range(100):
        u.EnumWindows(wndproc(find),0)
        if found:
            u.SetWindowPos(found[0],0,-25000,-25000,0,0,0x15)
            return found[0]
        time.sleep(.04)
    raise RuntimeError("Missing window: "+title)

def button(items, label):
    return next(h for h,t,k in items if t==label and k=="Button")

def content(items):
    visible=[h for h,t,k in items if "richedit" in k.lower() and u.IsWindowVisible(h)]
    assert len(visible)==1, visible
    s=c.create_unicode_buffer(40000)
    u.GetWindowTextW(visible[0],s,len(s))
    return s.value

def watch():
    dialog=window("ONPX GUI")
    ctrls=controls(dialog)
    try:
        accept=next(h for h,t,k in ctrls if "accept the license" in t)
        install=button(ctrls,"Install")
        terms=content(ctrls)
        gpu=sys.argv[1]=="gpu"
        assert "ONPX GUI - BSD 3-Clause" in terms and "cldev602 and ONPX contributors" in terms
        assert "NVIDIA CUDA Toolkit" in terms if gpu else "NVIDIA" not in terms
        assert "Redistribution and use" in terms and "SUCH DAMAGE." in terms
        assert "~~~" not in terms and "## " not in terms and "portable demo" not in terms
        assert len(terms)<2600 and "cldev602-dotcom" not in terms
        assert not u.IsWindowEnabled(install) and not u.SendMessageW(accept,240,0,0)
        u.PostMessageW(button(ctrls,"Third-party licenses..."),245,0,0)
        child=window("Third-party licenses")
        pages=controls(child)
        try:
            lb=next(h for h,t,k in pages if k.lower()=="listbox")
            total=u.SendMessageW(lb,0x18b,0,0)
            assert total>=10
            docs=[]
            u.GetDlgCtrlID.argtypes=[H]
            for i in range(total):
                assert u.SendMessageW(lb,0x186,i,0)==i
                u.SendMessageW(child,0x111,65536+u.GetDlgCtrlID(lb),lb)
                time.sleep(.03)
                docs.append(content(pages))
            assert len(set(docs))==total and all(len(t)>100 for t in docs)
            all_text=" ".join(docs)
            assert "Independent JPEG Group" in all_text and "libwebp" in all_text
            assert "~~~" not in all_text and "## " not in all_text
            if gpu:
                assert "engine/onpx-fit.exe" in all_text and "notices/licenses/NVIDIA/EULA.txt" in all_text
                assert "End User License Agreement" in all_text and "bin/onpx-fit" not in all_text
            print("License length",len(terms),"third-party pages verified",total,flush=True)
        finally:
            u.PostMessageW(button(pages,"Back to setup"),245,0,0)
        for _ in range(40):
            if u.IsWindowEnabled(dialog):break
            time.sleep(.03)
        assert u.IsWindowEnabled(dialog) and not u.IsWindowEnabled(install)
        u.SendMessageW(accept,245,0,0)
        assert u.IsWindowEnabled(install)
        u.SendMessageW(accept,245,0,0)
        assert not u.IsWindowEnabled(install)
        result.append(True)
    finally:
        u.PostMessageW(button(ctrls,"Cancel"),245,0,0)

package=w.DWORD()
path=next(Path("dist").resolve().glob("ONPX-GUI-0.1.0-alpha-"+sys.argv[1].upper()+"-x64.msi"))
msi.MsiSetInternalUI(5,None)
assert not msi.MsiOpenPackageExW(str(path),1,c.byref(package))
thread=threading.Thread(target=watch,daemon=True)
guard=threading.Timer(16,os._exit,args=(4,))
guard.daemon=True
guard.start()
thread.start()
rc=msi.MsiDoActionW(package,"LicenseDlg")
msi.MsiCloseHandle(package)
thread.join(1)
assert result and rc==1602,(result,rc)
print("PASS: real license text, blocked by default, enabled on check, disabled on uncheck, canceled")
