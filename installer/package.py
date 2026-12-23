# SPDX-License-Identifier: BSD-3-Clause
"""Per-user Windows Installer database. Standard actions only, no scripts at install time."""
from pathlib import Path
import hashlib
import msilib as m
from msilib import schema, sequence
import uuid
import re
from .notices import VERSION, RELEASE, PUBLISHER, IJG, agreement, license_browser

NAMESPACE = uuid.UUID("c457185b-763d-4daa-8857-87c08435611f")
PRODUCT = "ONPX GUI"


def guid(key):
    return "{" + str(uuid.uuid5(NAMESPACE, key)).upper() + "}"


def dialogs(db, title, folder, flavor):
    def add(table, *rows):
        m.add_data(db, table, rows)
    add("TextStyle", ("Body","Segoe UI",9,0,None), ("Heading","Segoe UI",15,0,1))
    add("CheckBox", ("ACCEPT","1"), ("SHELLMENU","1"))
    gpu = flavor == "gpu"
    license_browser(db, folder/"notices", gpu)
    d = m.Dialog(db, "LicenseDlg", 50,50,420,338,3,title+" Setup", "Accept","Install","Cancel")
    d.text("Welcome",14,10,390,22,3,r"{\Heading}"+title+"    "+RELEASE)
    d.text("Info",15,36,390,16,3,"By "+PUBLISHER+"    |    Install for your Windows account.")
    d.control("Terms","ScrollableText",15,56,390,157,7,None,agreement(folder/"notices",gpu),None,None)
    d.text("Credit",15,218,390,23,3,IJG)
    d.checkbox("Accept",15,242,390,16,3,"ACCEPT","I &accept the license terms above.","Menus")
    d.checkbox("Menus",15,263,390,16,3,"SHELLMENU","Include &File Explorer conversion shortcuts.","Licenses")
    d.line("Line",0,290,420,1)
    d.pushbutton("Licenses",15,302,136,23,3,"&Third-party licenses...","Install").event("SpawnDialog","NoticesDlg")
    b=d.pushbutton("Install",244,302,76,23,1,"&Install","Cancel")
    b.condition("Enable","ACCEPT = \"1\"")
    b.condition("Disable","NOT ACCEPT")
    b.event("EndDialog","Return","ACCEPT = \"1\"",1)
    d.pushbutton("Cancel",327,302,76,23,3,"Cancel","Accept").event("EndDialog","Exit")
    d=m.Dialog(db,"ProgressDlg",50,50,360,112,1,title+" Setup","Cancel",None,"Cancel")
    d.text("Progress",14,12,330,20,3,r"{\Heading}Updating ONPX")
    d.control("Bar","ProgressBar",15,45,330,14,65537,None,None,None,None).mapping("SetProgress","Progress")
    d.pushbutton("Cancel",270,75,74,22,3,"Cancel",None).event("EndDialog","Exit")
    for dlg,heading,info in [
        ("Done","ONPX is ready","Open ONPX from the Start menu or double-click an .onpx file. If Windows asks, choose ONPX. Drop a folder onto Convert to process a batch."),
        ("Stopped","Setup canceled","No further action is needed."),
        ("Failure","Setup could not finish","Close ONPX and try again. Check free space and access to your local Programs folder.")]:
        d=m.Dialog(db,dlg,50,50,350,142,3,title+" Setup","Close","Close","Close")
        d.text("Heading",14,13,320,24,3,"{\\Heading}"+heading)
        d.text("Detail",14,44,320,48,3,info)
        d.pushbutton("Close",260,105,75,23,3,"Finish",None).event("EndDialog","Return")


def package(folder, flavor):
    assert m.Win64
    title = PRODUCT+" ("+flavor.upper()+")"
    Path("dist").mkdir(exist_ok=True)
    path=Path("dist")/f"ONPX-GUI-{RELEASE}-{flavor.upper()}-x64.msi"
    db=m.init_database(str(path),schema,title,guid("product/"+VERSION+"/"+flavor),VERSION,PUBLISHER)
    def add(table,*rows):
        m.add_data(db,table,rows)
    # Per-user, compressed, no admin privileges or network access required.
    info=db.GetSummaryInformation(20)
    info.SetProperty(m.PID_WORDCOUNT,10)
    info.SetProperty(m.PID_PAGECOUNT,500)
    info.Persist()
    del info
    add("Property",("DefaultUIFont","Body"),("UpgradeCode",guid("upgrade")),
        ("ARPPRODUCTICON","onpx.ico"),("ARPNOMODIFY","1"),("ARPNOREPAIR","1"),
        ("SecureCustomProperties","ACCEPT;SHELLMENU;HANDLER;OTHERONPX"))
    add("Icon",("onpx.ico",m.Binary("build/onpx.ico")))
    add("RegLocator",("HandlerLookup",0,".onpx",None,18),
        ("AppLookup",1,r"Software\ONPX\GUI","Installed",18))
    add("AppSearch",("HANDLER","HandlerLookup"),("OTHERONPX","AppLookup"))
    add("LaunchCondition",("Installed OR (VersionNT64 >= 603 AND NOT ALLUSERS)","Use a current 64-bit Windows account."),
        ("Installed OR NOT OTHERONPX","Uninstall the existing ONPX GUI from Installed Apps before updating."))
    add("Directory",("TARGETDIR",None,"SourceDir"),("LocalAppDataFolder","TARGETDIR","."),
        ("UserApps","LocalAppDataFolder","Programs"),("APPDIR","UserApps","ONPX"),
        ("ProgramMenuFolder","TARGETDIR","."))
    add("Feature",("Main",None,"ONPX","Viewer and converter",1,1,"APPDIR",0))
    def component(key, directory="APPDIR",condition=None):
        # Per-user registry key paths keep the app separate from machine-wide file types.
        add("Component",(key,guid(flavor+"/"+key),directory,260,condition,"reg"+key))
        add("FeatureComponents",("Main",key))
        add("Registry",("reg"+key,1,r"Software\ONPX\GUI",key,VERSION,key))

    component("Installed")
    component("DefaultType",condition="NOT HANDLER")
    component("ShellMenus",condition='SHELLMENU = "1"')
    rows=[]
    def reg(key,name,value,comp="Installed"):
        rows.append(("R"+str(len(rows)),1,"Software\\"+key,name,value,comp))
    reg(r"Classes\.onpx",None,"ONPX.Image","DefaultType")
    reg(r"Classes\.onpx\OpenWithProgids","ONPX.Image","#x")
    reg(r"Classes\ONPX.Image",None,"ONPX image")
    reg(r"Classes\ONPX.Image\DefaultIcon",None,'"[#AppExe]",0')
    reg(r"Classes\ONPX.Image\shell\open\command",None,'"[#AppExe]" "%1"')
    reg(r"Classes\Applications\ONPX.exe","FriendlyAppName","ONPX")
    reg(r"Classes\Applications\ONPX.exe\shell\open\command",None,'"[#AppExe]" "%1"')
    reg(r"Classes\Applications\ONPX.exe\SupportedTypes",".onpx","")
    reg(r"RegisteredApplications","ONPX",r"Software\ONPX\GUI\Capabilities")
    reg(r"ONPX\GUI\Capabilities","ApplicationName","ONPX")
    reg(r"ONPX\GUI\Capabilities","ApplicationDescription","View ONPX files and convert still images.")
    reg(r"ONPX\GUI\Capabilities\FileAssociations",".onpx","ONPX.Image")
    for ext in [".onpx",".png",".jpg",".jpeg",".webp",".avif","Directory"]:
        key="Classes\\"+("Directory" if ext=="Directory" else "SystemFileAssociations\\"+ext)+r"\shell\ONPX.Convert"
        caption="Convert folder with ONPX" if ext=="Directory" else "Export PNG with ONPX" if ext==".onpx" else "Convert to ONPX"
        reg(key,None,caption,"ShellMenus")
        reg(key,"Icon",'"[#AppExe]",0',"ShellMenus")
        reg(key,"MultiSelectModel","Single","ShellMenus")
        reg(key+r"\command",None,'"[#AppExe]" --convert "%1"',"ShellMenus")
    add("Registry",*rows)
    add("Shortcut",("Start","ProgramMenuFolder","ONPX","Installed","[#AppExe]",None,
                     "View and convert ONPX images",None,"onpx.ico",0,1,"APPDIR"))
    dirs={Path("."):"APPDIR"}
    cab=m.CAB("Payload.cab")
    def filename(p,num):
        n=p.name
        if re.fullmatch(r"[A-Za-z0-9_-]{1,8}(\.[A-Za-z0-9_-]{1,3})?",n):
            return n
        return f"O{num:07d}|{n}"

    for i,p in enumerate(sorted(folder.rglob("*")),1):
        rel=p.relative_to(folder)
        if p.is_dir():
            dirs[rel]="Dir"+str(i)
            add("Directory",(dirs[rel],dirs[rel.parent],filename(p,i)))
    for key in dirs.values():
        if key!="APPDIR":component(key,key)
        add("RemoveFile",("rm"+key,"Installed",None,key,2))
    for i,p in enumerate(sorted(x for x in folder.rglob("*") if x.is_file()),1):
        rel=p.relative_to(folder)
        comp=dirs[rel.parent]
        if comp=="APPDIR":comp="Installed"
        logical="AppExe" if rel==Path("ONPX.exe") else "File"+str(i)
        seq,_=cab.append(str(p.relative_to(Path.cwd())),p.name,logical)
        add("File",(logical,comp,filename(p,i),p.stat().st_size,None,None,512,seq))
    dialogs(db,title,folder,flavor)
    add("InstallUISequence",("AppSearch",None,40),("LaunchConditions",None,100),
        ("CostInitialize",None,800),("FileCost",None,900),("CostFinalize",None,1000),
        ("LicenseDlg","NOT Installed",1100),("ProgressDlg",None,1200),("ExecuteAction",None,1300),
        ("Done","NOT REMOVE",-1),("Stopped",None,-2),("Failure",None,-3))
    add("InstallExecuteSequence",("AppSearch",None,40),("LaunchConditions",None,100),
        ("ConfirmTerms",'NOT Installed AND NOT (ACCEPT = "1")',1050),
        ("BlockReinstall",'Installed AND NOT REMOVE AND NOT REINSTALL',1060))
    add("CustomAction",("ConfirmTerms",19,None,"Accept the ONPX license in setup to continue."),
        ("BlockReinstall",19,None,"ONPX is installed. Open ONPX from the Start menu or uninstall it from Installed Apps."))
    actions={"CostInitialize","FileCost","CostFinalize","InstallValidate","InstallInitialize",
             "InstallFinalize","InstallFiles","RemoveFiles","ProcessComponents","UnpublishFeatures",
             "RemoveRegistryValues","RemoveShortcuts","RemoveFolders","CreateShortcuts","WriteRegistryValues",
             "RegisterUser","RegisterProduct","PublishFeatures","PublishProduct"}
    add("InstallExecuteSequence",*[(k,cond,n) for k,cond,n in sequence.InstallExecuteSequence if k in actions])
    cab.commit(db)
    del db
    with path.open("rb") as f:
        sha=hashlib.file_digest(f,"sha256").hexdigest()
    path.with_suffix(".sha256").write_text(sha+"  "+path.name+"\n",encoding="ascii")
    print(path,path.stat().st_size,sha)
