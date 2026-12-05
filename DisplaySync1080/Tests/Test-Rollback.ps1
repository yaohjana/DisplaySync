$ErrorActionPreference='Stop'
# Fake native API and fake registry: no display or registry mutations.
Add-Type @"
using System;
namespace DisplaySync { public static class NativeMethods {
 public static bool FailRestore; public static int Restores, Broadcasts;
 public static object CaptureConfiguration(){return "snapshot";}
 public static void RestoreConfiguration(object saved){Restores++;if(FailRestore)throw new Exception("device removed");}
 public static bool BroadcastDisplaySettings(){Broadcasts++;return true;}
}}
"@
$source=Join-Path (Split-Path $PSScriptRoot -Parent) 'DisplaySync1080.ps1'
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($source,[ref]$tokens,[ref]$errors)
if($errors.Count){throw ($errors | Out-String)}
foreach($name in @('Save-DisplayConfiguration','Restore-DisplayConfiguration')){
 $fn=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true)
 Invoke-Expression $fn.Extent.Text
}
function Initialize-DisplayApi {}
$script:registry=@{LogPixels=96;Win8DpiScaling=0}
function Get-ItemProperty {param($Path) [pscustomobject]$script:registry}
function New-ItemProperty {param($Path,$Name,$Value,$PropertyType,[switch]$Force) $script:registry[$Name]=$Value}
function Remove-ItemProperty {param($Path,$Name) $script:registry.Remove($Name)}
function Assert-True([bool]$condition,[string]$name){if(-not $condition){throw "FAIL: $name"};"PASS: $name"}
$saved=Save-DisplayConfiguration
Assert-True ($saved.Native -eq 'snapshot' -and $saved.Scale.LogPixels -eq 96 -and $null -eq $saved.Scale.DesktopDPIOverride) 'Snapshot preserves original scale values and absent properties'
$script:registry=@{LogPixels=120;Win8DpiScaling=1;DesktopDPIOverride=0}
Restore-DisplayConfiguration $saved
Assert-True ($script:registry.LogPixels -eq 96 -and $script:registry.Win8DpiScaling -eq 0 -and -not $script:registry.ContainsKey('DesktopDPIOverride')) 'Rollback restores previous scale and removes newly added property'
Assert-True ([DisplaySync.NativeMethods]::Restores -eq 1 -and [DisplaySync.NativeMethods]::Broadcasts -eq 1) 'Rollback restores native topology and broadcasts settings'
[DisplaySync.NativeMethods]::FailRestore=$true
$script:registry.LogPixels=120
$caught=$false
try{Restore-DisplayConfiguration $saved}catch{$caught=$_.Exception.Message -match 'device removed'}
Assert-True ($caught -and $script:registry.LogPixels -eq 96) 'Disconnected device reports restore failure but still restores scale'
'All rollback tests passed. All native and registry operations mocked.'
