[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$Startup,
    [switch]$Install,
    [switch]$InstallSilent,
    [switch]$Remove,
    [switch]$Status,
    [switch]$Silent,
    [switch]$Force,
    [switch]$CreateShortcut,
    [switch]$ShortcutMode,
    [switch]$TopologyStatus,
    [switch]$HelperStatus,
    [switch]$SingleAttempt,
    [switch]$Classroom
)

$ErrorActionPreference = 'Stop'
$script:AppName = 'DisplaySync1080'
$script:AppVersion = '2.5.0'
$script:Developer = 'Dennis.Z'
$script:TaskName = 'DisplaySync1080 - Logon'
$script:InstallDir = Join-Path $env:ProgramData $script:AppName
$script:InstalledScript = Join-Path $script:InstallDir 'DisplaySync1080.ps1'
$script:InstalledVersionFile = Join-Path $script:InstallDir 'VERSION.txt'
$script:RunKey = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run'
$script:LogDir = Join-Path $env:LOCALAPPDATA $script:AppName
$script:LogFile = Join-Path $script:LogDir 'DisplaySync1080.log'
$script:DesktopShortcutName = '螢幕豆豆.lnk'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }

function Write-AppLog {
    param([string]$Message)
    try {
        if (-not (Test-Path $script:LogDir)) {
            New-Item -ItemType Directory -Path $script:LogDir -Force | Out-Null
        }
        Add-Content -LiteralPath $script:LogFile -Encoding UTF8 -Value "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')  $Message"
    } catch { }
}

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Invoke-DisplayStage {
    param([string]$Name, [scriptblock]$Action)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    Write-AppLog "階段開始：$Name"
    try { & $Action } finally { Write-AppLog "階段結束：$Name；耗時=$($watch.Elapsed.TotalSeconds.ToString('F2')) 秒。" }
}

function Invoke-Elevated {
    param([ValidateSet('Install','InstallSilent','Remove','CreateShortcut')][string]$Action)
    $arguments = "-NoProfile -ExecutionPolicy Bypass -STA -File `"$PSCommandPath`" -$Action"
    if ($Classroom) { $arguments += ' -Classroom' }
    $process = Start-Process powershell.exe -Verb RunAs -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "操作未完成（代碼 $($process.ExitCode)）。可能是使用者取消了權限要求。" }
}

function Get-DesktopShortcutPath {
    $commonDesktop = [Environment]::GetFolderPath('CommonDesktopDirectory')
    if (-not $commonDesktop) { $commonDesktop = Join-Path $env:PUBLIC 'Desktop' }
    return Join-Path $commonDesktop $script:DesktopShortcutName
}

function Install-DesktopShortcut {
    if (-not (Test-IsAdministrator)) { Invoke-Elevated CreateShortcut; return }
    if (-not (Test-Path $script:InstalledScript)) {
        throw '尚未安裝 DisplaySync1080，請先執行 Install.cmd 或 InstallSilent.cmd。'
    }
    $shortcutPath = Get-DesktopShortcutPath
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = Join-Path $script:InstallDir 'DisplayHelper.exe'
    $shortcut.Arguments = ''
    $shortcut.WorkingDirectory = $script:InstallDir
    $shortcut.Description = '開啟螢幕豆豆，由你決定何時同步螢幕'
    $shortcut.IconLocation = "$($shortcut.TargetPath),0"
    $shortcut.WindowStyle = 7
    $shortcut.Save()
    $oldShortcut = Join-Path (Split-Path $shortcutPath -Parent) '螢幕同步校正.lnk'
    Remove-Item -LiteralPath $oldShortcut -Force -ErrorAction SilentlyContinue
    Write-AppLog "已建立公用桌面捷徑：$shortcutPath"
}

function Stop-OldAppInstances {
    Remove-ItemProperty -Path $script:RunKey -Name $script:AppName -Force -ErrorAction SilentlyContinue
    try {
        $oldProcesses = Get-CimInstance Win32_Process -ErrorAction Stop | Where-Object {
            $_.ProcessId -ne $PID -and
            $_.Name -match '^powershell(\.exe)?$' -and
            $_.CommandLine -and
            $_.CommandLine.IndexOf($script:InstalledScript, [StringComparison]::OrdinalIgnoreCase) -ge 0
        }
        foreach ($oldProcess in $oldProcesses) {
            Stop-Process -Id $oldProcess.ProcessId -Force -ErrorAction SilentlyContinue
        }
        $helperPath = Join-Path $script:InstallDir 'DisplayHelper.exe'
        Get-CimInstance Win32_Process -Filter "Name='DisplayHelper.exe'" -ErrorAction Stop | Where-Object {
            $_.ExecutablePath -and $_.ExecutablePath.Equals($helperPath, [StringComparison]::OrdinalIgnoreCase)
        } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
        if ($oldProcesses) { Start-Sleep -Seconds 2 }
    } catch {
        Write-AppLog "無法列舉舊版程序，繼續進行覆蓋安裝：$($_.Exception.Message)"
    }
}

function Show-CorrectionOverlay {
    Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
    [xml]$overlayXaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Title="螢幕同步校正" Width="640" Height="270" WindowStartupLocation="CenterScreen" ResizeMode="NoResize" WindowStyle="None" Topmost="True" ShowInTaskbar="True" Background="#F7F9FC" FontFamily="Microsoft JhengHei UI">
  <Border BorderBrush="#1769AA" BorderThickness="2" Padding="30">
    <Grid>
      <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
      <TextBlock Name="OverlayTitle" Grid.Row="0" Text="進行螢幕自動同步校正中" FontSize="24" FontWeight="SemiBold" Foreground="#17202A" HorizontalAlignment="Center"/>
      <TextBlock Name="OverlayDetail" Grid.Row="1" Width="560" Margin="0,14,0,18" Text="請暫時勿操作，畫面可能會短暫閃爍。" FontSize="16" Foreground="#52606D" TextWrapping="Wrap" TextAlignment="Center" HorizontalAlignment="Center"/>
      <ProgressBar Name="OverlayProgress" Grid.Row="2" Height="8" IsIndeterminate="True" Foreground="#1769AA"/>
      <TextBlock Grid.Row="3" Margin="0,18,0,0" Text="DisplaySync1080 · Developed by Dennis.Z" FontSize="11" Foreground="#7B8794" HorizontalAlignment="Center"/>
    </Grid>
  </Border>
</Window>
'@
    $reader = New-Object System.Xml.XmlNodeReader $overlayXaml
    $overlayWindow = [Windows.Markup.XamlReader]::Load($reader)
    $overlay = [pscustomobject]@{
        Window = $overlayWindow
        Title = $overlayWindow.FindName('OverlayTitle')
        Detail = $overlayWindow.FindName('OverlayDetail')
        Progress = $overlayWindow.FindName('OverlayProgress')
    }
    $overlayWindow.Show()
    $overlayWindow.Activate() | Out-Null
    $overlayWindow.Dispatcher.Invoke([Action]{}, 'Background')
    return $overlay
}

function Update-CorrectionOverlay {
    param($Overlay, [string]$Title, [string]$Detail, [ValidateSet('Working','Success','Error')][string]$State)
    if ($null -eq $Overlay) { return }
    $Overlay.Title.Text = $Title
    $Overlay.Detail.Text = $Detail
    $Overlay.Progress.IsIndeterminate = $State -eq 'Working'
    $Overlay.Progress.Value = if ($State -eq 'Success') { 100 } else { 0 }
    $Overlay.Progress.Foreground = if ($State -eq 'Error') { '#B42318' } elseif ($State -eq 'Success') { '#16845B' } else { '#1769AA' }
    $Overlay.Window.Dispatcher.Invoke([Action]{}, 'Background')
}

function Initialize-DisplayApi {
    if ('DisplaySync.NativeMethods' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace DisplaySync {
    public static class NativeMethods {
        public const int ENUM_CURRENT_SETTINGS = -1;
        public const int CDS_UPDATEREGISTRY = 0x00000001;
        public const int CDS_NORESET = 0x10000000;
        public const int DISP_CHANGE_SUCCESSFUL = 0;
        public const int DM_PELSWIDTH = 0x00080000;
        public const int DM_PELSHEIGHT = 0x00100000;
        public const uint SDC_APPLY = 0x00000080;
        public const uint SDC_TOPOLOGY_CLONE = 0x00000002;
        public const uint SDC_TOPOLOGY_EXTEND = 0x00000004;
        public const uint SDC_PATH_PERSIST_IF_REQUIRED = 0x00000800;
        private const uint QDC_ALL_PATHS = 0x00000001;
        private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        private const uint QDC_DATABASE_CURRENT = 0x00000004;
        private const uint DISPLAYCONFIG_PATH_ACTIVE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        public struct LUID {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_PATH_SOURCE_INFO {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_RATIONAL {
            public uint Numerator;
            public uint Denominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_PATH_TARGET_INFO {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            [MarshalAs(UnmanagedType.Bool)] public bool targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_PATH_INFO {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Explicit, Size = 48)]
        public struct DISPLAYCONFIG_MODE_UNION {
            [FieldOffset(0)] public ulong data0;
            [FieldOffset(8)] public ulong data1;
            [FieldOffset(16)] public ulong data2;
            [FieldOffset(24)] public ulong data3;
            [FieldOffset(32)] public ulong data4;
            [FieldOffset(40)] public ulong data5;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DISPLAYCONFIG_MODE_INFO {
            public uint infoType;
            public uint id;
            public LUID adapterId;
            public DISPLAYCONFIG_MODE_UNION mode;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER {
            public uint type, size; public LUID adapterId; public uint id;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME request);
        public sealed class TopologySnapshot {
            public int ActiveTargetCount;
            public int AvailableTargetCount;
            public int ActiveSourceCount;
            public uint TopologyId;
            public bool IsClone;
            public bool Reliable;
            public int ErrorCode;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAY_DEVICE {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODE {
            private const int CCHDEVICENAME = 32;
            private const int CCHFORMNAME = 32;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCHDEVICENAME)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCHFORMNAME)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2;
            public int dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE device, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ChangeDisplaySettingsEx(string deviceName, ref DEVMODE devMode, IntPtr hwnd, int flags, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ChangeDisplaySettingsEx(string deviceName, IntPtr devMode, IntPtr hwnd, int flags, IntPtr param);
        [DllImport("user32.dll")]
        public static extern int SetDisplayConfig(uint numPathArrayElements, IntPtr pathArray, uint numModeInfoArrayElements, IntPtr modeInfoArray, uint flags);
        [DllImport("user32.dll", EntryPoint = "SetDisplayConfig")]
        private static extern int SetSavedDisplayConfig(uint pathCount, [In] DISPLAYCONFIG_PATH_INFO[] paths,
            uint modeCount, [In] DISPLAYCONFIG_MODE_INFO[] modes, uint flags);
        public sealed class SavedConfiguration {
            public DISPLAYCONFIG_PATH_INFO[] Paths;
            public DISPLAYCONFIG_MODE_INFO[] Modes;
        }
        public static SavedConfiguration CaptureConfiguration() {
            for(int attempt=0;attempt<4;attempt++) {
                uint paths,modes;
                int code=GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS,out paths,out modes);
                if(code!=0) throw new System.ComponentModel.Win32Exception(code);
                var p=new DISPLAYCONFIG_PATH_INFO[Math.Max(1,(int)paths)];
                var m=new DISPLAYCONFIG_MODE_INFO[Math.Max(1,(int)modes)];
                code=QueryDisplayConfigNoTopology(QDC_ONLY_ACTIVE_PATHS,ref paths,p,ref modes,m,IntPtr.Zero);
                if(code==122) continue;
                if(code!=0) throw new System.ComponentModel.Win32Exception(code);
                if(paths==0) throw new InvalidOperationException("無法保存目前顯示配置，停止校正。");
                Array.Resize(ref p,(int)paths); Array.Resize(ref m,(int)modes);
                return new SavedConfiguration {Paths=p,Modes=m};
            }
            throw new InvalidOperationException("連線持續變動，無法保存顯示配置。");
        }
        public static void RestoreConfiguration(SavedConfiguration saved) {
            // Restore exactly the captured source/target modes; never silently choose alternatives.
            int code=SetSavedDisplayConfig((uint)saved.Paths.Length,saved.Paths,(uint)saved.Modes.Length,saved.Modes,0x20|0x80);
            if(code!=0) throw new System.ComponentModel.Win32Exception(code,"無法還原原顯示配置，裝置可能已拔除。");
        }
        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);
        [DllImport("user32.dll", EntryPoint = "QueryDisplayConfig")]
        private static extern int QueryDisplayConfigNoTopology(uint flags, ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[] pathArray, ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);
        [DllImport("user32.dll", EntryPoint = "QueryDisplayConfig")]
        private static extern int QueryDisplayConfigWithTopology(uint flags, ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[] pathArray, ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, out uint currentTopologyId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);

        public static bool BroadcastDisplaySettings() {
            UIntPtr result;
            return SendMessageTimeout(new IntPtr(0xffff), 0x001A, UIntPtr.Zero, "Control Panel\\Desktop", 0x0002, 2000, out result) != IntPtr.Zero;
        }

        private static string PathKey(LUID adapterId, uint id) {
            return adapterId.HighPart.ToString("X8") + adapterId.LowPart.ToString("X8") + ":" + id.ToString();
        }

        private static int ReadPaths(uint flags, out DISPLAYCONFIG_PATH_INFO[] paths, out uint topologyId) {
            paths = new DISPLAYCONFIG_PATH_INFO[0];
            topologyId = 0;
            for (int attempt = 0; attempt < 4; attempt++) {
                uint pathCount;
                uint modeCount;
                int sizeResult = GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount);
                if (sizeResult != 0) return sizeResult;
                DISPLAYCONFIG_PATH_INFO[] pathBuffer = new DISPLAYCONFIG_PATH_INFO[Math.Max(1, (int)pathCount)];
                DISPLAYCONFIG_MODE_INFO[] modeBuffer = new DISPLAYCONFIG_MODE_INFO[Math.Max(1, (int)modeCount)];
                int result;
                if (flags == QDC_DATABASE_CURRENT) {
                    result = QueryDisplayConfigWithTopology(flags, ref pathCount, pathBuffer, ref modeCount, modeBuffer, out topologyId);
                } else {
                    result = QueryDisplayConfigNoTopology(flags, ref pathCount, pathBuffer, ref modeCount, modeBuffer, IntPtr.Zero);
                }
                if (result == 122) continue;
                if (result != 0) return result;
                Array.Resize(ref pathBuffer, (int)pathCount);
                paths = pathBuffer;
                return 0;
            }
            return 122;
        }

        public static string[] GetActiveSourceNames() {
            DISPLAYCONFIG_PATH_INFO[] paths;
            uint ignored;
            int code=ReadPaths(QDC_ONLY_ACTIVE_PATHS,out paths,out ignored);
            if(code!=0) throw new System.ComponentModel.Win32Exception(code,"無法讀取目前作用中的顯示來源。");
            var keys=new System.Collections.Generic.HashSet<string>();
            var names=new System.Collections.Generic.List<string>();
            foreach(DISPLAYCONFIG_PATH_INFO path in paths) {
                if((path.flags & DISPLAYCONFIG_PATH_ACTIVE)==0) continue;
                if(!keys.Add(PathKey(path.sourceInfo.adapterId,path.sourceInfo.id))) continue;
                var request=new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                request.header.type=1; // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
                request.header.size=(uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                request.header.adapterId=path.sourceInfo.adapterId;
                request.header.id=path.sourceInfo.id;
                code=DisplayConfigGetDeviceInfo(ref request);
                if(code!=0) throw new System.ComponentModel.Win32Exception(code,"作用中顯示來源名稱尚未就緒。");
                if(string.IsNullOrEmpty(request.viewGdiDeviceName)) throw new InvalidOperationException("作用中顯示來源名稱為空。");
                names.Add(request.viewGdiDeviceName);
            }
            if(names.Count==0) throw new InvalidOperationException("未偵測到作用中的顯示來源。");
            return names.ToArray();
        }

        public static TopologySnapshot GetTopologySnapshot() {
            TopologySnapshot snapshot = new TopologySnapshot();
            DISPLAYCONFIG_PATH_INFO[] activePaths;
            DISPLAYCONFIG_PATH_INFO[] allPaths;
            DISPLAYCONFIG_PATH_INFO[] databasePaths;
            uint ignoredTopology;
            uint databaseTopology;
            int activeResult = ReadPaths(QDC_ONLY_ACTIVE_PATHS, out activePaths, out ignoredTopology);
            int allResult = ReadPaths(QDC_ALL_PATHS, out allPaths, out ignoredTopology);
            int databaseResult = ReadPaths(QDC_DATABASE_CURRENT, out databasePaths, out databaseTopology);

            System.Collections.Generic.HashSet<string> activeTargets = new System.Collections.Generic.HashSet<string>();
            System.Collections.Generic.HashSet<string> activeSources = new System.Collections.Generic.HashSet<string>();
            System.Collections.Generic.HashSet<string> availableTargets = new System.Collections.Generic.HashSet<string>();

            if (activeResult == 0) {
                foreach (DISPLAYCONFIG_PATH_INFO path in activePaths) {
                    if ((path.flags & DISPLAYCONFIG_PATH_ACTIVE) == 0) continue;
                    if (path.targetInfo.targetAvailable) {
                        activeTargets.Add(PathKey(path.targetInfo.adapterId, path.targetInfo.id));
                    }
                    activeSources.Add(PathKey(path.sourceInfo.adapterId, path.sourceInfo.id));
                }
            }
            if (allResult == 0) {
                foreach (DISPLAYCONFIG_PATH_INFO path in allPaths) {
                    if (path.targetInfo.targetAvailable) {
                        availableTargets.Add(PathKey(path.targetInfo.adapterId, path.targetInfo.id));
                    }
                }
            }
            foreach (string target in activeTargets) availableTargets.Add(target);

            snapshot.ActiveTargetCount = activeTargets.Count;
            snapshot.AvailableTargetCount = availableTargets.Count;
            snapshot.ActiveSourceCount = activeSources.Count;
            snapshot.TopologyId = databaseResult == 0 ? databaseTopology : 0;
            snapshot.IsClone = activeTargets.Count > 1 && activeSources.Count == 1;
            snapshot.Reliable = activeResult == 0 && allResult == 0;
            snapshot.ErrorCode = activeResult != 0 ? activeResult : (allResult != 0 ? allResult : databaseResult);
            return snapshot;
        }
    }
}
'@
}

function Get-ActiveDisplayDevices {
    Initialize-DisplayApi
    # Clone paths share a source. Legacy ATTACHED_TO_DESKTOP flags may still list a retired source.
    foreach ($name in [DisplaySync.NativeMethods]::GetActiveSourceNames()) {
        [pscustomobject]@{ DeviceName=$name; DeviceString='作用中顯示來源'; StateFlags=1 }
    }
}
function Get-CurrentPhysicalDisplayModes {
    $modes = New-Object System.Collections.Generic.List[object]
    foreach ($device in @(Get-ActiveDisplayDevices)) {
        $mode = New-Object DisplaySync.NativeMethods+DEVMODE
        $mode.dmSize = [Runtime.InteropServices.Marshal]::SizeOf($mode)
        if ([DisplaySync.NativeMethods]::EnumDisplaySettings($device.DeviceName, -1, [ref]$mode)) {
            $modes.Add([pscustomobject]@{
                DeviceName = $device.DeviceName
                Width = $mode.dmPelsWidth
                Height = $mode.dmPelsHeight
                Frequency = $mode.dmDisplayFrequency
            })
        } else {
            throw "作用中顯示來源 $($device.DeviceName) 的目前模式尚未就緒，請等待連線穩定。"
        }
    }
    return $modes.ToArray()
}

function Get-DisplayTopologySnapshot {
    Initialize-DisplayApi
    $snapshot = [DisplaySync.NativeMethods]::GetTopologySnapshot()
    Write-AppLog "顯示拓撲：可用目標=$($snapshot.AvailableTargetCount)，作用中目標=$($snapshot.ActiveTargetCount)，作用中來源=$($snapshot.ActiveSourceCount)，拓撲ID=$($snapshot.TopologyId)，Clone=$($snapshot.IsClone)，可靠=$($snapshot.Reliable)，錯誤=$($snapshot.ErrorCode)。"
    return $snapshot
}

function Test-DesiredDisplayState {
    param([switch]$Stabilize)
    # Screen.Bounds is DPI-virtualized (1920x1080 appears as 1536x864 at
    # 125% scaling), so physical resolution must come from DEVMODE.
    $physicalModes = @(Get-CurrentPhysicalDisplayModes)
    if ($physicalModes.Count -eq 0) { return $false }
    $all1080 = @($physicalModes | Where-Object {
        $_.Width -ne 1920 -or $_.Height -ne 1080
    }).Count -eq 0
    if (-not $all1080 -or -not (Test-DisplayScale125)) { return $false }

    $topology = Get-DisplayTopologySnapshot
    if ($Stabilize) {
        for ($sample = 1; $sample -le 2; $sample++) {
            Start-Sleep -Seconds 2
            $nextTopology = Get-DisplayTopologySnapshot
            if (-not $nextTopology.Reliable -or
                $nextTopology.AvailableTargetCount -ne $topology.AvailableTargetCount -or
                $nextTopology.ActiveTargetCount -ne $topology.ActiveTargetCount -or
                $nextTopology.ActiveSourceCount -ne $topology.ActiveSourceCount) { return $false }
            $topology = $nextTopology
            $physicalModes = @(Get-CurrentPhysicalDisplayModes)
            if ($physicalModes.Count -eq 0 -or @($physicalModes | Where-Object {
                $_.Width -ne 1920 -or $_.Height -ne 1080
            }).Count -gt 0 -or -not (Test-DisplayScale125)) { return $false }
        }
    }
    if (-not $topology.Reliable) { return $false }
    if ($topology.AvailableTargetCount -le 1) {
        return $topology.ActiveTargetCount -eq 1
    }
    return $topology.IsClone -and $topology.ActiveTargetCount -eq $topology.AvailableTargetCount
}

function Test-DisplayScale125 {
    try {
        $desktop = Get-ItemProperty -Path 'HKCU:\Control Panel\Desktop' -ErrorAction Stop
        return [int]$desktop.LogPixels -eq 120 -and [int]$desktop.Win8DpiScaling -eq 1
    } catch {
        return $false
    }
}

function Set-DisplayScale125 {
    $desktopKey = 'HKCU:\Control Panel\Desktop'
    New-ItemProperty -Path $desktopKey -Name 'LogPixels' -Value 120 -PropertyType DWord -Force | Out-Null
    New-ItemProperty -Path $desktopKey -Name 'Win8DpiScaling' -Value 1 -PropertyType DWord -Force | Out-Null
    New-ItemProperty -Path $desktopKey -Name 'DesktopDPIOverride' -Value 0 -PropertyType DWord -Force | Out-Null
    [void][DisplaySync.NativeMethods]::BroadcastDisplaySettings()
    if (-not (Test-DisplayScale125)) { throw '無法將顯示縮放設定儲存為 125%。' }
    Write-AppLog '顯示縮放已設定為 125%（120 DPI）。'
}

function Set-DeviceResolution1080 {
    param([string]$DeviceName)
    $currentMode = New-Object DisplaySync.NativeMethods+DEVMODE
    $currentMode.dmSize = [Runtime.InteropServices.Marshal]::SizeOf($currentMode)
    if (-not [DisplaySync.NativeMethods]::EnumDisplaySettings($DeviceName, -1, [ref]$currentMode)) {
        throw "無法讀取顯示來源 $DeviceName 的目前模式。"
    }

    $targetMode = $null
    $fallbackMode = $null
    for ($modeIndex = 0; $modeIndex -lt 1024; $modeIndex++) {
        $candidate = New-Object DisplaySync.NativeMethods+DEVMODE
        $candidate.dmSize = [Runtime.InteropServices.Marshal]::SizeOf($candidate)
        if (-not [DisplaySync.NativeMethods]::EnumDisplaySettings($DeviceName, $modeIndex, [ref]$candidate)) { break }
        if ($candidate.dmPelsWidth -eq 1920 -and $candidate.dmPelsHeight -eq 1080) {
            if ($null -eq $fallbackMode -and $candidate.dmBitsPerPel -ge 32) { $fallbackMode = $candidate }
            if ($candidate.dmBitsPerPel -eq $currentMode.dmBitsPerPel -and
                $candidate.dmDisplayFrequency -eq $currentMode.dmDisplayFrequency) {
                $targetMode = $candidate
                break
            }
            if ($candidate.dmBitsPerPel -eq 32 -and $candidate.dmDisplayFrequency -eq 60) { $targetMode = $candidate }
        }
    }
    if ($null -eq $targetMode) { $targetMode = $fallbackMode }
    if ($null -eq $targetMode) { throw "顯示來源 $DeviceName 沒有可用的 1920x1080 模式。" }
    $targetMode.dmFields = 0x00040000 -bor 0x00080000 -bor 0x00100000 -bor 0x00400000
    $testCode = [DisplaySync.NativeMethods]::ChangeDisplaySettingsEx(
        $DeviceName, [ref]$targetMode, [IntPtr]::Zero, 0x00000002, [IntPtr]::Zero
    )
    $code = [DisplaySync.NativeMethods]::ChangeDisplaySettingsEx(
        $DeviceName, [ref]$targetMode, [IntPtr]::Zero, 0, [IntPtr]::Zero
    )
    if ($code -ne 0) {
        throw "$DeviceName 的 1920x1080 套用失敗（套用 $code、測試 $testCode；目前 $($currentMode.dmPelsWidth)x$($currentMode.dmPelsHeight)/$($currentMode.dmBitsPerPel)bit/$($currentMode.dmDisplayFrequency)Hz；目標 $($targetMode.dmBitsPerPel)bit/$($targetMode.dmDisplayFrequency)Hz；fields=0x$('{0:X}' -f $targetMode.dmFields)）。"
    }
    return "$DeviceName=1920x1080 ($($targetMode.dmDisplayFrequency) Hz)"
}

function Test-DisplayResolution1080 {
    Start-Sleep -Seconds 2
    $physicalModes = @(Get-CurrentPhysicalDisplayModes)
    if ($physicalModes.Count -eq 0) { throw '無法讀取顯示來源的實體解析度。' }
    $invalidScreens = @($physicalModes | Where-Object {
        $_.Width -ne 1920 -or $_.Height -ne 1080
    })
    if ($invalidScreens.Count -gt 0) {
        $sizes = ($physicalModes | ForEach-Object {
            "$($_.DeviceName)=$($_.Width)x$($_.Height)@$($_.Frequency)Hz"
        }) -join ', '
        throw "解析度驗證未通過（$sizes）。"
    }
    return '1920x1080 已套用並驗證'
}

function Test-CorrectDisplayTopology {
    param([bool]$ExpectMultipleDisplays)
    Start-Sleep -Seconds 1
    $topology = Get-DisplayTopologySnapshot
    if (-not $topology.Reliable) {
        throw "無法驗證顯示拓撲（CCD 錯誤 $($topology.ErrorCode)）。"
    }
    if ($ExpectMultipleDisplays) {
        if ($topology.AvailableTargetCount -lt 2) {
            throw '校正期間找不到第二個可用顯示目標，請確認大電視訊號線與電源。'
        }
        if (-not $topology.IsClone -or $topology.ActiveTargetCount -ne $topology.AvailableTargetCount) {
            throw "同步拓撲驗證未通過（可用 $($topology.AvailableTargetCount)、作用中 $($topology.ActiveTargetCount)、來源 $($topology.ActiveSourceCount)）。"
        }
    } elseif ($topology.AvailableTargetCount -gt 1) {
        throw '校正期間新偵測到第二個顯示目標，將重新以多螢幕同步模式處理。'
    }
    return $topology
}

function Save-DisplayConfiguration {
    Initialize-DisplayApi
    $native = [DisplaySync.NativeMethods]::CaptureConfiguration()
    $scale = @{}
    $desktop = Get-ItemProperty -Path 'HKCU:\Control Panel\Desktop' -ErrorAction Stop
    foreach ($name in @('LogPixels','Win8DpiScaling','DesktopDPIOverride')) {
        $property = $desktop.PSObject.Properties[$name]
        $scale[$name] = if ($null -eq $property) { $null } else { $property.Value }
    }
    return [pscustomobject]@{ Native=$native; Scale=$scale }
}

function Restore-DisplayConfiguration {
    param($Saved)
    $errors = @()
    try { [DisplaySync.NativeMethods]::RestoreConfiguration($Saved.Native) } catch { $errors += $_.Exception.Message }
    foreach ($name in $Saved.Scale.Keys) {
        try {
            if ($null -eq $Saved.Scale[$name]) {
                if ($null -ne (Get-ItemProperty -Path 'HKCU:\Control Panel\Desktop').PSObject.Properties[$name]) {
                    Remove-ItemProperty -Path 'HKCU:\Control Panel\Desktop' -Name $name -ErrorAction Stop
                }
            } else {
                New-ItemProperty -Path 'HKCU:\Control Panel\Desktop' -Name $name -Value $Saved.Scale[$name] -PropertyType DWord -Force | Out-Null
            }
        } catch { $errors += $_.Exception.Message }
    }
    [void][DisplaySync.NativeMethods]::BroadcastDisplaySettings()
    if ($errors.Count) { throw ($errors -join '; ') }
}

function Invoke-DisplaySyncCore {
    param([switch]$ForceApply)
    $saved = $null
    try {
        if (-not $ForceApply -and (Test-DesiredDisplayState)) {
            $message = '目前已是單螢幕 1920x1080 或全部螢幕 1920x1080 同步顯示，無需變更。'
            Write-AppLog $message
            return $message
        }

        $devices = @(Get-ActiveDisplayDevices)
        if ($devices.Count -eq 0) { throw '未偵測到有效的顯示器。' }
        $topologyBefore = Get-DisplayTopologySnapshot
        $physicalCount = $topologyBefore.AvailableTargetCount
        if (-not $topologyBefore.Reliable) {
            try {
                $physicalCount = @(Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorID -ErrorAction Stop | Where-Object Active).Count
            } catch { $physicalCount = $devices.Count }
        }
        $isMultiDisplay = $physicalCount -gt 1 -or $devices.Count -gt 1
        $saved = Save-DisplayConfiguration

        Write-AppLog "偵測到 $physicalCount 個實體螢幕、$($devices.Count) 個桌面輸出。"
        if ($isMultiDisplay) {
            Write-AppLog '先暫時切換延伸拓撲，以便驅動程式接受各顯示來源的解析度。'
            $extendFlags = [DisplaySync.NativeMethods]::SDC_APPLY -bor
                           [DisplaySync.NativeMethods]::SDC_TOPOLOGY_EXTEND -bor
                           [DisplaySync.NativeMethods]::SDC_PATH_PERSIST_IF_REQUIRED
            $extendCode = Invoke-DisplayStage '準備延伸拓撲' {
                [DisplaySync.NativeMethods]::SetDisplayConfig(0, [IntPtr]::Zero, 0, [IntPtr]::Zero, $extendFlags)
            }
            if ($extendCode -ne 0) { throw "無法準備延伸顯示拓撲（代碼 $extendCode）。" }
            Start-Sleep -Seconds 3
            $devices = @(Get-ActiveDisplayDevices)
            foreach ($device in $devices) {
                [void](Invoke-DisplayStage "套用解析度 $($device.DeviceName)" { Set-DeviceResolution1080 -DeviceName $device.DeviceName })
            }

            Write-AppLog '多螢幕：透過 SetDisplayConfig 直接套用同步（複製）拓撲。'
            $cloneFlags = [DisplaySync.NativeMethods]::SDC_APPLY -bor
                          [DisplaySync.NativeMethods]::SDC_TOPOLOGY_CLONE -bor
                          [DisplaySync.NativeMethods]::SDC_PATH_PERSIST_IF_REQUIRED
            $cloneCode = Invoke-DisplayStage '套用同步拓撲' {
                [DisplaySync.NativeMethods]::SetDisplayConfig(0, [IntPtr]::Zero, 0, [IntPtr]::Zero, $cloneFlags)
            }
            if ($cloneCode -ne 0) {
                throw "Windows 無法直接套用同步顯示拓撲（SetDisplayConfig 代碼 $cloneCode）。"
            }
            Start-Sleep -Seconds 3
            $devices = @(Get-ActiveDisplayDevices)
            Write-AppLog "同步拓撲完成，重新設定 $($devices.Count) 個共用顯示來源為 1920x1080。"
            foreach ($device in $devices) {
                [void](Invoke-DisplayStage "同步後套用解析度 $($device.DeviceName)" { Set-DeviceResolution1080 -DeviceName $device.DeviceName })
            }
        } else {
            Write-AppLog '單螢幕：保留目前顯示拓撲。'
            [void](Invoke-DisplayStage '單螢幕套用解析度' { Set-DeviceResolution1080 -DeviceName $devices[0].DeviceName })
        }

        $resolutionResult = Invoke-DisplayStage '驗證解析度' { Test-DisplayResolution1080 }
        Invoke-DisplayStage '儲存縮放設定並通知應用程式' { Set-DisplayScale125 }
        [void](Test-CorrectDisplayTopology -ExpectMultipleDisplays $isMultiDisplay)
        if (-not (Test-DesiredDisplayState -Stabilize)) { throw '最後穩定性驗證未通過：校正期間顯示設定有變化。' }
        if ($isMultiDisplay) {
            $message = "偵測到兩個以上螢幕，已同步設定成 1920x1080，字型大小已調整成 125%，調整完成。"
        } else {
            $message = "目前只有偵測到一個螢幕，已經自動調整成 1920x1080，字型大小調整成 125%，調整完成。"
        }
        Write-AppLog ($message -replace "`r?`n", '; ')
        return $message
    } catch {
        Write-AppLog "套用失敗：$($_.Exception.Message)"
        if ($null -ne $saved) {
            try { Restore-DisplayConfiguration $saved; Write-AppLog '已送出原顯示配置與縮放設定的還原。' }
            catch { Write-AppLog "還原失敗：$($_.Exception.Message)；請確認訊號線並手動同步。" }
        }
        throw
    }
}

function Set-DisplaySync1080 {
    param([switch]$ForceApply)
    $mutex = New-Object System.Threading.Mutex($false, 'Local\DisplaySync1080.Correction')
    $acquired = $false
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        try { $acquired = $mutex.WaitOne(0) }
        catch [System.Threading.AbandonedMutexException] { $acquired = $true }
        if (-not $acquired) { throw '另一個螢幕校正正在進行，請等待完成後再試。' }
        Invoke-DisplaySyncCore -ForceApply:$ForceApply
    } finally {
        if ($acquired) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
        Write-AppLog "校正工作結束；總耗時=$($watch.Elapsed.TotalSeconds.ToString('F2')) 秒。"
    }
}

function Install-App {
    param([switch]$UseSilentStartup)
    if (-not (Test-IsAdministrator)) {
        $elevatedAction = if ($UseSilentStartup) { 'InstallSilent' } else { 'Install' }
        Invoke-Elevated $elevatedAction
        return
    }
    $sourceRoot = Split-Path $PSCommandPath -Parent
    if (-not (Test-Path (Join-Path $sourceRoot 'DisplayHelper.exe'))) { throw '缺少 DisplayHelper.exe，請完整解壓縮新版安裝包。' }
    if (-not (Test-Path (Join-Path $sourceRoot 'DisplayHelper.exe.config'))) { throw '缺少 DisplayHelper.exe.config，請完整解壓縮新版安裝包。' }
    if (-not (Test-Path (Join-Path $sourceRoot 'Assets/helper.ico'))) { throw '缺少 Assets 圖示檔案，請完整解壓縮新版安裝包。' }
    $profile = Join-Path $sourceRoot 'Profiles/ClassroomDefaults.xml'
    if ($Classroom -and -not (Test-Path $profile)) { throw '缺少教室預設，請完整解壓縮安裝包。' }
    Stop-OldAppInstances
    New-Item -ItemType Directory -Path $script:InstallDir -Force | Out-Null
    if ($Classroom) {
        Copy-Item -LiteralPath $profile -Destination (Join-Path $script:InstallDir 'ClassroomDefaults.xml') -Force
    }
    if ((Resolve-Path $PSCommandPath).Path -ne $script:InstalledScript) {
        Copy-Item -LiteralPath $PSCommandPath -Destination $script:InstalledScript -Force
        Copy-Item -LiteralPath (Join-Path $sourceRoot 'DisplayHelper.exe') -Destination $script:InstallDir -Force
        Copy-Item -LiteralPath (Join-Path $sourceRoot 'DisplayHelper.exe.config') -Destination $script:InstallDir -Force
        $assetTarget = Join-Path $script:InstallDir 'Assets'
        New-Item -ItemType Directory -Path $assetTarget -Force | Out-Null
        Copy-Item -Path (Join-Path $sourceRoot 'Assets/*') -Destination $assetTarget -Force
        if (Test-Path $profile) {
            $profilesTarget = Join-Path $script:InstallDir 'Profiles'
            New-Item -ItemType Directory -Path $profilesTarget -Force | Out-Null
            Copy-Item -LiteralPath $profile -Destination $profilesTarget -Force
        }
    }
    Set-Content -LiteralPath $script:InstalledVersionFile -Value "$($script:AppVersion)`r`nDeveloped by $($script:Developer)" -Encoding UTF8
    $runCommand = "`"$(Join-Path $script:InstallDir 'DisplayHelper.exe')`" --startup"
    New-ItemProperty -Path $script:RunKey -Name $script:AppName -Value $runCommand -PropertyType String -Force | Out-Null
    Install-DesktopShortcut
    if (Get-Command Unregister-ScheduledTask -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $script:TaskName -Confirm:$false -ErrorAction SilentlyContinue
    }
    Write-AppLog "版本 $($script:AppVersion) 安裝完成；教室部署=$Classroom。安裝後不立即校正；下次啟動依教室預設與個人設定處理。Developed by $($script:Developer)。"
}

function Remove-App {
    if (-not (Test-IsAdministrator)) { Invoke-Elevated Remove; return }
    Stop-OldAppInstances
    if (Get-Command Unregister-ScheduledTask -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $script:TaskName -Confirm:$false -ErrorAction SilentlyContinue
    }
    Remove-ItemProperty -Path $script:RunKey -Name $script:AppName -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'DisplaySync1080.Helper' -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Get-DesktopShortcutPath) -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $script:InstallDir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $script:LogDir -Recurse -Force -ErrorAction SilentlyContinue
}

function Get-AppStatus {
    $runValue = $null
    try {
        $runProperty = Get-ItemProperty -Path $script:RunKey -Name $script:AppName -ErrorAction Stop
        $runValue = $runProperty.PSObject.Properties[$script:AppName].Value
    } catch {
        $runValue = $null
    }
    if (-not $runValue -or -not (Test-Path $script:InstalledScript)) {
        return "尚未安裝所有使用者啟動項目。`r`n可直接開啟螢幕豆豆，管理目前使用者的啟動偏好。"
    }
    $installedVersion = if (Test-Path $script:InstalledVersionFile) { (Get-Content $script:InstalledVersionFile -First 1).Trim() } else { '舊版（無版本資料）' }
    $startupMode = if ($runValue -match 'DisplayHelper.exe') { '螢幕豆豆（自動同步預設關閉，依使用者設定）' } else { '舊版自動校正，請升級安裝' }
    try {
        $topology = Get-DisplayTopologySnapshot
        $displayState = if ($topology.AvailableTargetCount -le 1) {
            '目前只有一個可用螢幕'
        } elseif ($topology.IsClone -and $topology.ActiveTargetCount -eq $topology.AvailableTargetCount) {
            "已同步（$($topology.ActiveTargetCount) 個螢幕）"
        } else {
            "尚未同步（可用 $($topology.AvailableTargetCount)、作用中 $($topology.ActiveTargetCount)、來源 $($topology.ActiveSourceCount)）"
        }
    } catch { $displayState = '無法讀取顯示拓撲' }
    $lastLog = if (Test-Path $script:LogFile) { Get-Content $script:LogFile -Tail 1 } else { '目前使用者尚無執行紀錄' }
    "已安裝版本：$installedVersion`r`n自動執行：已安裝（適用所有使用者）`r`n開機校正模式：$startupMode`r`n顯示拓撲：$displayState`r`n最近紀錄：$lastLog"
}

if ($Startup -or $ShortcutMode) {
    $helperPath = Join-Path (Split-Path $PSCommandPath -Parent) 'DisplayHelper.exe'
    $arguments = if ($Startup) { '--startup' } else { '--show' }
    Start-Process -FilePath $helperPath -ArgumentList $arguments -WindowStyle Hidden
    exit 0
}
if ($HelperStatus) {
    try {
        $topology = Get-DisplayTopologySnapshot
        $modes = @(Get-CurrentPhysicalDisplayModes)
        $scale = Test-DisplayScale125
        $desired = $topology.Reliable -and $topology.ActiveTargetCount -ge 1 -and
            $topology.ActiveTargetCount -eq $topology.AvailableTargetCount -and
            ($topology.AvailableTargetCount -le 1 -or $topology.IsClone) -and
            $modes.Count -gt 0 -and @($modes | Where-Object { $_.Width -ne 1920 -or $_.Height -ne 1080 }).Count -eq 0 -and $scale
        [pscustomobject]@{
            Reliable = $topology.Reliable; IsClone = $topology.IsClone; Scale125 = $scale; Desired = $desired
            AvailableTargets = $topology.AvailableTargetCount; ActiveTargets = $topology.ActiveTargetCount
            ActiveSources = $topology.ActiveSourceCount; Modes = $modes
        } | ConvertTo-Json -Depth 4 -Compress
        exit 0
    } catch { Write-AppLog "小幫手狀態讀取失敗：$($_.Exception.Message)"; [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
}
if ($Apply) {
    $forceRequested = $Force -or $ShortcutMode
    if ($forceRequested) {
        Write-AppLog '使用者啟動強制校正模式，略過「無需變更」判斷並完整重套顯示設定。'
    }
    $correctionStarted = Get-Date
    $overlay = if ($Silent) { $null } else { Show-CorrectionOverlay }
    $attempt = 0
    while ($true) {
        $attempt++
        try {
            $result = Set-DisplaySync1080 -ForceApply:$forceRequested
            $elapsedSeconds = [Math]::Max(1, [Math]::Round(((Get-Date) - $correctionStarted).TotalSeconds))
            Update-CorrectionOverlay -Overlay $overlay -Title '調整完成' -Detail "$result 共耗時 $elapsedSeconds 秒。" -State Success
            Write-AppLog "同步完成，共耗時 $elapsedSeconds 秒。"
            if ($null -ne $overlay) {
                Start-Sleep -Seconds 4
                $overlay.Window.Close()
            }
            exit 0
        }
        catch {
            Write-AppLog "第 $attempt 次自動套用失敗：$($_.Exception.Message)"
            [Console]::Error.WriteLine("DisplaySync1080：$($_.Exception.Message)")
            if ($SingleAttempt) { exit 1 }
            if ($attempt -lt 2) {
                Update-CorrectionOverlay -Overlay $overlay -Title '正在重新嘗試同步校正' -Detail "第 $attempt 次未完成，請繼續暫時勿操作。" -State Working
                Start-Sleep -Seconds 8
                continue
            }
            if ($Silent) {
                Write-AppLog '無聲模式已嘗試兩次仍未完成，不顯示互動視窗。'
                exit 1
            }
            Update-CorrectionOverlay -Overlay $overlay -Title '同步失敗' -Detail "已嘗試 $attempt 次，請選擇是否繼續嘗試。" -State Error
            $choice = [System.Windows.MessageBox]::Show(
                $overlay.Window,
                "同步校正已嘗試 $attempt 次仍未完成。`r`n`r`n錯誤：$($_.Exception.Message)`r`n`r`n是否繼續嘗試？",
                '同步失敗',
                [System.Windows.MessageBoxButton]::YesNo,
                [System.Windows.MessageBoxImage]::Warning
            )
            if ($choice -eq [System.Windows.MessageBoxResult]::Yes) {
                Update-CorrectionOverlay -Overlay $overlay -Title '繼續嘗試同步校正' -Detail '請暫時勿操作，畫面可能會短暫閃爍。' -State Working
                Start-Sleep -Seconds 3
                continue
            }
            $overlay.Window.Close()
            exit 1
        }
    }
}
if ($Install -or $InstallSilent) {
    try {
        if (-not (Test-IsAdministrator)) {
            $elevatedAction = if ($InstallSilent) { 'InstallSilent' } else { 'Install' }
            Invoke-Elevated $elevatedAction
            exit 0
        }
        Install-App -UseSilentStartup:$InstallSilent
        exit 0
    } catch { Write-AppLog "安裝失敗：$($_.Exception.Message)"; exit 1 }
}
if ($Remove) {
    try { Remove-App; exit 0 } catch { Write-AppLog "移除失敗：$($_.Exception.Message)"; exit 1 }
}
if ($Status) {
    try { Get-AppStatus; exit 0 } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
}
if ($TopologyStatus) {
    try {
        $snapshot = Get-DisplayTopologySnapshot
        "AvailableTargets=$($snapshot.AvailableTargetCount); ActiveTargets=$($snapshot.ActiveTargetCount); ActiveSources=$($snapshot.ActiveSourceCount); TopologyId=$($snapshot.TopologyId); IsClone=$($snapshot.IsClone); Reliable=$($snapshot.Reliable); Error=$($snapshot.ErrorCode)"
        exit 0
    } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
}
if ($CreateShortcut) {
    try { Install-DesktopShortcut; exit 0 } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
}

# Default management entry opens the helper; it never applies display settings.
$helperPath = Join-Path (Split-Path $PSCommandPath -Parent) 'DisplayHelper.exe'
if (-not (Test-Path $helperPath)) { throw '找不到 DisplayHelper.exe，請完整解壓縮新版安裝包。' }
Start-Process -FilePath $helperPath -WindowStyle Hidden
