$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe' }
$output = Join-Path $root 'DisplayHelper.exe'
$source = Join-Path $PSScriptRoot 'DisplayHelper.cs'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$references = @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll', '/r:System.Xml.dll', '/r:System.Core.dll')
# First pass can export the same vector mascot as PNG and a multi-resolution ICO.
& $compiler /nologo /target:winexe /optimize+ /platform:anycpu /utf8output "/out:$output" "/win32manifest:$manifest" @references $source
if ($LASTEXITCODE -ne 0) { throw 'Helper compilation failed.' }
$assets = Join-Path $root 'Assets'
$export = Start-Process -FilePath $output -ArgumentList "--export-assets `"$assets`"" -WindowStyle Hidden -Wait -PassThru
if ($export.ExitCode -ne 0) { throw 'Asset export failed.' }
& $compiler /nologo /target:winexe /optimize+ /platform:anycpu /utf8output "/out:$output" "/win32manifest:$manifest" "/win32icon:$assets/helper.ico" @references $source
if ($LASTEXITCODE -ne 0) { throw 'Helper icon compilation failed.' }
Write-Output "Built $output"
