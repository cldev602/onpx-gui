# SPDX-License-Identifier: BSD-3-Clause
param([Parameter(Mandatory=$true)][string]$App)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$demo=(Resolve-Path -LiteralPath "build\fixtures\demo.onpx").Path
$folder=(Resolve-Path -LiteralPath "build\fixtures").Path
function Test-OnpxInvocation([string]$Arguments,[string]$Match,[string]$ButtonName) {
    $process=Start-Process -FilePath $App -ArgumentList $Arguments -WindowStyle Hidden -PassThru
    try {
        for($n=0;$n -lt 80;$n++) {
            Start-Sleep -Milliseconds 150
            $process.Refresh()
            if($process.HasExited){throw 'App exited unexpectedly'}
            if($process.MainWindowTitle -notlike $Match){continue}
            $win=[System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            $condition=New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$ButtonName
            $control=$win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
            if($control -and $control.Current.IsEnabled) {
                Write-Output "PASS $Match with $ButtonName"
                return
            }
        }
        throw "Could not verify app state: $Match and $ButtonName"
    } finally {
        if(-not $process.HasExited) {
            $null=$process.CloseMainWindow()
            if(-not $process.WaitForExit(3000)) {$process.Kill();$process.WaitForExit()}
        }
        $process.Dispose()
    }
}
Test-OnpxInvocation ('"'+$demo+'"') 'demo.onpx*ONPX' 'Export PNG'
Test-OnpxInvocation ('--convert "'+$folder+'"') 'Convert*ONPX' 'Convert 8 files'
