param([string]$OutputDirectory=(Join-Path $PSScriptRoot '../../artifacts/tests-v2.5.0'))
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$output=Join-Path ([IO.Path]::GetFullPath($OutputDirectory)) 'ClassroomTests.exe'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if(-not (Test-Path $compiler)){$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'}
& $compiler /nologo /target:exe /main:ClassroomTests "/out:$output" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.Core.dll (Join-Path $root 'Helper/DisplayHelper.cs') (Join-Path $PSScriptRoot 'ClassroomTests.cs')
if($LASTEXITCODE -ne 0){throw 'Compile failed'}
& $output (Join-Path $root 'Profiles/ClassroomDefaults.xml') ([IO.Path]::GetFullPath($OutputDirectory)) | Tee-Object (Join-Path $OutputDirectory 'classroom-tests.txt')
if($LASTEXITCODE -ne 0){throw 'Classroom tests failed'}
