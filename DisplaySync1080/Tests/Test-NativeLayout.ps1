$ErrorActionPreference='Stop'
$source=Join-Path (Split-Path $PSScriptRoot -Parent) 'DisplaySync1080.ps1'
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($source,[ref]$tokens,[ref]$errors)
if($errors.Count){throw ($errors | Out-String)}
$fn=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Initialize-DisplayApi'},$true)
Invoke-Expression $fn.Extent.Text
Initialize-DisplayApi
function Assert-True([bool]$ok,[string]$name){if(-not $ok){throw "FAIL: $name"};"PASS: $name"}
$modeType=[type][DisplaySync.NativeMethods+DISPLAYCONFIG_MODE_INFO]
$size=[Runtime.InteropServices.Marshal]::SizeOf([Activator]::CreateInstance($modeType))
Assert-True ($size -eq 64) 'Mode structure matches native 64-byte layout'
$pathSize=[Runtime.InteropServices.Marshal]::SizeOf((New-Object DisplaySync.NativeMethods+DISPLAYCONFIG_PATH_INFO))
Assert-True ($pathSize -eq 72) 'Path structure matches native 72-byte layout'
$first=[Runtime.InteropServices.Marshal]::AllocHGlobal($size)
$second=[Runtime.InteropServices.Marshal]::AllocHGlobal($size)
try {
 $bytes=New-Object byte[] $size
 for($i=0;$i -lt $size;$i++){$bytes[$i]=($i+1)}
 [Runtime.InteropServices.Marshal]::Copy($bytes,0,$first,$size)
 $reader=[Runtime.InteropServices.Marshal].GetMethod("PtrToStructure",[type[]]@([IntPtr],[Type]))
 $mode=$reader.Invoke($null,[object[]]@($first,$modeType))
 [Runtime.InteropServices.Marshal]::StructureToPtr($mode,$second,$false)
 $roundtrip=New-Object byte[] $size
 [Runtime.InteropServices.Marshal]::Copy($second,$roundtrip,0,$size)
 Assert-True ([Convert]::ToBase64String($bytes) -eq [Convert]::ToBase64String($roundtrip)) 'Full target timing and source mode bytes survive snapshot marshaling'
} finally {[Runtime.InteropServices.Marshal]::FreeHGlobal($first);[Runtime.InteropServices.Marshal]::FreeHGlobal($second)}
'Native declarations compiled; no display APIs were invoked.'
