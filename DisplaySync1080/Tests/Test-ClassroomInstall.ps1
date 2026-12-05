$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$script:SourceScript=Join-Path $root 'DisplaySync1080.ps1'
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($script:SourceScript,[ref]$tokens,[ref]$errors)
$fn=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Install-App'},$true)
# Redirect only the source automatic variable; use the production installer control flow.
Invoke-Expression ($fn.Extent.Text.Replace('$PSCommandPath','$script:SourceScript'))
$script:InstallDir=Join-Path $PSScriptRoot '../../artifacts/tests-v2.5.0/mock-install'
$script:InstalledScript=Join-Path $script:InstallDir 'DisplaySync1080.ps1'
$script:InstalledVersionFile=Join-Path $script:InstallDir 'VERSION.txt'
$script:AppName='DisplaySync1080';$script:AppVersion='2.5.0';$script:Developer='test';$script:RunKey='mock-registry'
function Test-IsAdministrator {return $true}
function Stop-OldAppInstances {}
function Install-DesktopShortcut {}
function Write-AppLog {param($Message)}
function New-ItemProperty {param($Path,$Name,$Value,$PropertyType,[switch]$Force) $script:runCommand=$Value}
function Get-Command {param($Name) if($Name -ne 'Unregister-ScheduledTask'){throw 'Unexpected command lookup'}}
function Assert-True([bool]$ok,[string]$name){if(-not $ok){throw "FAIL: $name"};"PASS: $name"}
$Classroom=$true
Install-App
Assert-True ((Test-Path (Join-Path $script:InstallDir 'ClassroomDefaults.xml')) -and (Test-Path (Join-Path $script:InstallDir 'Profiles/ClassroomDefaults.xml'))) 'Classroom deployment copies active defaults and reinstall template'
Assert-True ($script:runCommand -match 'DisplayHelper.exe" --startup') 'All-user login command launches helper without immediate correction'
$Classroom=$false
Install-App
Assert-True (Test-Path (Join-Path $script:InstallDir 'ClassroomDefaults.xml')) 'Ordinary upgrade preserves existing classroom deployment'
'Installer file staging tested; processes, registry, shortcuts and scheduled tasks were mocked.'
