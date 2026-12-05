$ErrorActionPreference = 'Stop'
$source = Join-Path (Split-Path $PSScriptRoot -Parent) 'DisplaySync1080.ps1'
$tokens = $null
$errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($source, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw ($errors | Out-String) }
# Load only pure/control-flow functions. Never execute the entry point or display APIs.
foreach ($name in @('Test-DesiredDisplayState', 'Set-DisplaySync1080')) {
    $functionAst = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    Invoke-Expression $functionAst.Extent.Text
}
function Assert-True { param([bool]$Value, [string]$Name) if (-not $Value) { throw "FAIL: $Name" }; "PASS: $Name" }
function Write-AppLog { param($Message) }
$script:width = 1920
$script:scale = $true
$script:targets = 1
$script:change = ''
function Get-CurrentPhysicalDisplayModes { [pscustomobject]@{ Width=$script:width; Height=1080 } }
function Test-DisplayScale125 { $script:scale }
function Get-DisplayTopologySnapshot { [pscustomobject]@{ AvailableTargetCount=$script:targets; ActiveTargetCount=1; ActiveSourceCount=1; Reliable=$true; IsClone=$false } }
function Start-Sleep {
    param($Seconds)
    if ($script:change -eq 'resolution') { $script:width=1280 }
    if ($script:change -eq 'scale') { $script:scale=$false }
    if ($script:change -eq 'topology') { $script:targets=2 }
}
Assert-True (Test-DesiredDisplayState -Stabilize) 'Stable desired display passes'
$script:change='resolution'
Assert-True (-not (Test-DesiredDisplayState -Stabilize)) 'Resolution changed during waiting is rejected'
$script:width=1920; $script:change='scale'
Assert-True (-not (Test-DesiredDisplayState -Stabilize)) 'Scale changed during waiting is rejected'
$script:scale=$true; $script:change='topology'
Assert-True (-not (Test-DesiredDisplayState -Stabilize)) 'New monitor during waiting is rejected'
$script:coreCalls=0
function Invoke-DisplaySyncCore { param([switch]$ForceApply) $script:coreCalls++; throw 'simulated worker failure' }
try { Set-DisplaySync1080 -ForceApply } catch { Assert-True ($_.Exception.Message -eq 'simulated worker failure') 'Core failure propagated' }
$mutex = New-Object Threading.Mutex($false, 'Local\DisplaySync1080.Correction')
try { $held=$mutex.WaitOne(0); Assert-True $held 'Correction mutex released after failure'; if ($held) { $mutex.ReleaseMutex() } } finally { $mutex.Dispose() }
# A different thread owns the mutex, so the wrapper must reject before calling the core.
Add-Type -TypeDefinition @'
using System;
using System.Threading;
public static class CorrectionLockTest {
    public static ManualResetEvent Ready = new ManualResetEvent(false);
    public static ManualResetEvent Release = new ManualResetEvent(false);
    public static Thread Start() {
        Thread thread = new Thread(() => {
            using (Mutex mutex = new Mutex(false, @"Local\DisplaySync1080.Correction")) {
                mutex.WaitOne(); Ready.Set(); Release.WaitOne(); mutex.ReleaseMutex();
            }
        });
        thread.IsBackground=true; thread.Start(); return thread;
    }
}
'@
$thread=[CorrectionLockTest]::Start()
try {
    if (-not [CorrectionLockTest]::Ready.WaitOne(5000)) { throw 'Lock test timed out' }
    $before=$script:coreCalls
    $rejected=$false
    try { Set-DisplaySync1080 -ForceApply } catch { $rejected=$true }
    Assert-True ($rejected -and $script:coreCalls -eq $before) 'Concurrent correction rejected before display changes'
} finally { [CorrectionLockTest]::Release.Set() | Out-Null; $thread.Join(5000) | Out-Null }
'All backend tests passed. No display settings were changed.'
