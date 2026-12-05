$ErrorActionPreference='Stop'
# This process uses a fake native API. No real topology, resolution, registry or sleep calls run.
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
namespace DisplaySync {
    public static class NativeMethods {
        public const uint SDC_APPLY=128, SDC_TOPOLOGY_CLONE=2, SDC_TOPOLOGY_EXTEND=4, SDC_PATH_PERSIST_IF_REQUIRED=2048;
        public static bool Clone, Single, MissingMode, QueryFailure, RejectClone;
        public static int Changes;
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        public struct DISPLAY_DEVICE {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string DeviceName;
            public int StateFlags;
        }
        public struct DEVMODE {public short dmSize; public int dmPelsWidth,dmPelsHeight,dmDisplayFrequency;}
        // Reproduces drivers that continue reporting DISPLAY2 as attached after cloning.
        public static bool EnumDisplayDevices(string name,uint index,ref DISPLAY_DEVICE device,uint flags) {
            if(index>=(Single ? 1 : 2)) return false;
            device.DeviceName=index==0 ? @"\\.\DISPLAY1" : @"\\.\DISPLAY2"; device.StateFlags=1; return true;
        }
        public static string[] GetActiveSourceNames() {
            if(QueryFailure) throw new InvalidOperationException("Simulated CCD failure");
            return Single || Clone ? new[]{@"\\.\DISPLAY1"} : new[]{@"\\.\DISPLAY1",@"\\.\DISPLAY2"};
        }
        public static int SetDisplayConfig(uint count,IntPtr paths,uint modeCount,IntPtr modes,uint flags) {
            Changes++;
            if((flags & SDC_TOPOLOGY_CLONE)!=0) {if(RejectClone) return 5; Clone=true;}
            else Clone=false;
            return 0;
        }
        public static bool EnumDisplaySettings(string name,int mode,ref DEVMODE settings) {
            if(MissingMode || Clone && name==@"\\.\DISPLAY2") return false;
            settings.dmPelsWidth=1920;settings.dmPelsHeight=1080;settings.dmDisplayFrequency=60;return true;
        }
    }
}
"@
$source=Join-Path (Split-Path $PSScriptRoot -Parent) 'DisplaySync1080.ps1'
$tokens=$null; $errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($source,[ref]$tokens,[ref]$errors)
if($errors.Count){throw ($errors | Out-String)}
foreach($name in @('Get-ActiveDisplayDevices','Get-CurrentPhysicalDisplayModes','Invoke-DisplaySyncCore')) {
    $fn=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true)
    Invoke-Expression $fn.Extent.Text
}
function Assert-True([bool]$value,[string]$name){if(-not $value){throw "FAIL: $name"}; "PASS: $name"}
function Initialize-DisplayApi {}
function Write-AppLog {param($Message)}
function Save-DisplayConfiguration { return 'saved-configuration' }
function Restore-DisplayConfiguration {param($Saved) $script:restored=$Saved }
function Invoke-DisplayStage {param($Name,[scriptblock]$Action) & $Action}
function Start-Sleep {param($Seconds)}
function Test-DesiredDisplayState {param([switch]$Stabilize) return $true}
function Test-DisplayResolution1080 {$script:verified=$true; return 'verified'}
function Set-DisplayScale125 {$script:scaled=$true}
function Test-CorrectDisplayTopology {param([bool]$ExpectMultipleDisplays)
    if($ExpectMultipleDisplays -and -not [DisplaySync.NativeMethods]::Clone){throw 'Clone verification failed'}
}
function Get-DisplayTopologySnapshot {
    [pscustomobject]@{Reliable=$true; AvailableTargetCount=$(if([DisplaySync.NativeMethods]::Single){1}else{2})}
}
function Set-DeviceResolution1080 {param([string]$DeviceName)
    $stage=if([DisplaySync.NativeMethods]::Clone){'clone'}else{'extend'}
    $script:resolutions.Add("$stage|$DeviceName")
    if([DisplaySync.NativeMethods]::Clone -and $DeviceName -eq '\\.\DISPLAY2'){throw 'Retired DISPLAY2 was incorrectly reused'}
}
$script:resolutions=New-Object 'System.Collections.Generic.List[string]'
$script:scaled=$false; $script:verified=$false
$result=Invoke-DisplaySyncCore -ForceApply
Assert-True ($script:resolutions.Count -eq 3) 'Two extended sources and one shared clone source are configured'
Assert-True ($script:resolutions[2] -eq 'clone|\\.\DISPLAY1') 'Retired DISPLAY2 is never reused after clone'
Assert-True ($script:scaled -and $script:verified -and $result -match '調整完成') 'Clone transition reaches scale and final verification instead of false failure'
Assert-True (@(Get-ActiveDisplayDevices).Count -eq 1) 'Stale attached-device flags do not add inactive clone sources'
Assert-True (@(Get-CurrentPhysicalDisplayModes).Count -eq 1) 'Mode reading uses only the active shared source'
[DisplaySync.NativeMethods]::MissingMode=$true
$rejected=$false
try {Get-CurrentPhysicalDisplayModes | Out-Null} catch {$rejected=$true}
Assert-True $rejected 'Missing active mode fails instead of silently returning incomplete data'
[DisplaySync.NativeMethods]::MissingMode=$false
[DisplaySync.NativeMethods]::QueryFailure=$true
$rejected=$false
try {Get-ActiveDisplayDevices | Out-Null} catch {$rejected=$true}
Assert-True $rejected 'Unreliable CCD query does not fall back to stale source names'
[DisplaySync.NativeMethods]::QueryFailure=$false
[DisplaySync.NativeMethods]::Clone=$false
[DisplaySync.NativeMethods]::RejectClone=$true
$script:scaled=$false; $rejected=$false
try {Invoke-DisplaySyncCore -ForceApply | Out-Null} catch {$rejected=$true}
Assert-True ($rejected -and -not $script:scaled) 'Actual clone failure is propagated and not reported as success'
Assert-True ($script:restored -eq 'saved-configuration') 'Failure restores configuration captured before extending'
[DisplaySync.NativeMethods]::Changes=0
function Save-DisplayConfiguration { throw 'snapshot failed' }
$rejected=$false
try { Invoke-DisplaySyncCore -ForceApply | Out-Null } catch { $rejected=$_.Exception.Message -eq 'snapshot failed' }
Assert-True ($rejected -and [DisplaySync.NativeMethods]::Changes -eq 0) 'Snapshot failure aborts before changing topology'
function Save-DisplayConfiguration { return 'saved-configuration' }
function Restore-DisplayConfiguration {param($Saved) throw 'rollback failed' }
$rejected=$false
try { Invoke-DisplaySyncCore -ForceApply | Out-Null } catch { $rejected=$_.Exception.Message -match 'Windows 無法直接套用' }
Assert-True $rejected 'Rollback failure preserves original correction error'
function Restore-DisplayConfiguration {param($Saved) $script:restored=$Saved }
[DisplaySync.NativeMethods]::RejectClone=$false
[DisplaySync.NativeMethods]::Single=$true
[DisplaySync.NativeMethods]::Changes=0
$script:resolutions.Clear()
$script:scaled=$false
Invoke-DisplaySyncCore -ForceApply | Out-Null
Assert-True ([DisplaySync.NativeMethods]::Changes -eq 0 -and $script:resolutions.Count -eq 1 -and $script:scaled) 'Single-display correction preserves topology'
'Topology transition tests passed. All native changes were mocked.'
