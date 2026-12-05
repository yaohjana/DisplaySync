# 螢幕豆豆 · DisplaySync1080

Windows 教室螢幕校正工具，適用於一台電腦接 VGA 小螢幕與 HDMI 大電視的情境。

目前版本：**2.5.0**。Developed by Dennis.Z。

授權：**GNU Affero General Public License v3.0 only（AGPL-3.0-only）**。

## 設計緣起

教室裡的電腦螢幕與大電視，經常使用不同的預設解析度；若顯示模式又被設為「延伸」而非「複製」，兩個螢幕就會呈現不同的桌面範圍。老師操作電腦上課時，滑鼠游標可能移到另一個畫面，讓人一時找不到游標，也難以確認學生看到的內容是否與自己相同。

此外，顯示設定可能受到還原系統或裝置偵測狀態影響，無法在重新開機後維持原先的設定。老師因此經常需要在每次上課前，重新調整解析度、文字顯示大小與畫面同步模式。這些步驟既繁瑣又容易遺漏，對不熟悉電腦設定的老師而言，更是額外的操作負擔，也占用了原本應該用於教學的時間。

「螢幕豆豆」便是為了解決這些教室日常問題而設計。它將常用的顯示設定整合成一鍵校正，並提供可選的教室自動模式，協助處理開機後設定跑掉、上課途中才開啟大電視等情況，減少重複設定與尋求協助的次數，讓老師能更順利地開始上課，把注意力留給教材與學生。

## 功能

- 校正顯示來源解析度為 1920×1080，並儲存 125% 縮放設定。
- 單螢幕保留目前拓撲；多螢幕使用複製顯示。
- 可選的教室模式持續檢查，涵蓋只開小螢幕、晚開電視及解析度再次變動。
- 自動校正前倒數 15 秒，可略過；全螢幕授課期間延後開始。
- 自動嘗試後冷卻至少 60 秒，連續失敗兩次停止，30 分鐘內最多自動嘗試三次。
- 校正前保存配置，出錯時嘗試還原；以系統匣、浮動豆豆與管理面板提供操作入口。

一般安裝預設不啟用自動校正。教室安裝會提供跨帳號的教室預設。

## 環境與建置

- Windows 10／11。
- .NET Framework 4.8、Windows PowerShell 5.1。
- 螢幕、轉接器及顯示卡需支援 1920×1080。

此儲存庫保存原始碼，不包含編譯後的 EXE。取得原始碼後，在專案根目錄執行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\DisplaySync1080\Helper\Build.ps1
```

建置腳本使用 Windows 上的 .NET Framework C# 編譯器，產生 `DisplaySync1080/DisplayHelper.exe` 及圖示資源。建置不會安裝程式或校正螢幕。

建置完成後可開啟 `DisplaySync1080/DisplayHelper.exe`。如需安裝，選擇：

| 入口 | 用途 |
|---|---|
| `DisplaySync1080/InstallClassroom.cmd` | 全機教室安裝，供後續登入持續檢查與校正 |
| `DisplaySync1080/Install.cmd` | 一般安裝；全新安裝預設不自動校正 |
| `DisplaySync1080/Manage.cmd` | 開啟管理介面 |
| `DisplaySync1080/Uninstall.cmd` | 移除全機安裝 |

全機安裝需要管理員權限。教室安裝完成不立即校正，下次啟動小幫手才依預設運作。使用還原系統的學校需將程式、教室預設及登入啟動項目納入還原基準。

## 專案結構

```text
.
├── .gitignore                  # 排除安裝備份、執行檔、壓縮檔及個人設定
├── .gitattributes              # 文字與 Windows 腳本換行規則
├── README.md
├── docs/
│   └── GITHUB_SETUP.md         # 初次建立 Private 儲存庫的步驟
└── DisplaySync1080/
    ├── Helper/
    │   ├── DisplayHelper.cs    # 介面、教室模式、監測與設定
    │   ├── Build.ps1           # 建置及圖示產生
    │   └── app.manifest
    ├── DisplaySync1080.ps1     # Windows 顯示 API、校正、還原與安裝
    ├── DisplayHelper.exe.config
    ├── Assets/                # 介面圖示與圖片，保留於版本控制
    ├── Profiles/
    │   └── ClassroomDefaults.xml  # 通用教室預設，不是個人設定
    ├── Tests/                 # 測試原始碼、腳本與實機驗收清單
    ├── VERSION.txt
    ├── 使用說明.txt
    └── *.cmd / *.bat           # 安裝、管理與相容入口
```

本機 `artifacts/` 中的歷史版本、測試輸出與安裝備份不納入儲存庫。各版本 ZIP 與 EXE 也不納入 Git；需要提供安裝包時，另放到 GitHub Release 附件。

## 測試

在專案根目錄使用獨立的 Windows PowerShell 程序執行各測試，避免假原生 API 型別互相影響：

```powershell
$tests = @(
    'Test-Backend',
    'Test-TopologyTransition',
    'Test-Rollback',
    'Test-NativeLayout',
    'Test-Classroom',
    'Test-ClassroomInstall'
)
foreach ($test in $tests) {
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\DisplaySync1080\Tests\$test.ps1"
    if ($LASTEXITCODE -ne 0) { throw "$test failed" }
}
```

小幫手完整回歸測試需先建置：

```powershell
New-Item -ItemType Directory -Force .\artifacts\verification | Out-Null
$result = Join-Path $PWD 'artifacts\verification\helper-tests.txt'
$process = Start-Process .\DisplaySync1080\DisplayHelper.exe `
    -ArgumentList "--self-test `"$result`"" -WindowStyle Hidden -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Helper tests failed; see $result" }
```

測試輸出寫入已排除的 `artifacts/`。這些測試不實際切換螢幕；原生設定與安裝寫入使用模擬，部分測試會建立介面供檢查。

2.5.0 開發時已通過 332 項檢查。這是該版本的本機驗證紀錄，不代表已執行 GitHub CI 或完成所有教室硬體驗收。

## 限制與文件

電視待機時可能仍被 Windows 偵測到；程式無法判斷電視是否亮著或選對 HDMI 輸入。校正驗證的是顯示來源解析度，不保證電視的實際訊號時序相同。

125% 縮放是儲存設定，部分應用程式需要重新登入才完整生效。裝置移除、驅動拒絕或工作逾時遭終止時，不能保證還原成功。

- [完整使用與部署說明](DisplaySync1080/使用說明.txt)
- [實機驗收清單](DisplaySync1080/Tests/驗收清單.md)
- [GitHub 儲存庫設定與公開步驟](docs/GITHUB_SETUP.md)

## 授權與原始碼

Copyright (C) 2026 Dennis.Z。

本專案採用 **GNU Affero General Public License，僅第 3 版**（SPDX：`AGPL-3.0-only`），不包含「或任何更新版本」的授權選項。完整條文見 [LICENSE](LICENSE)。除另有明示外，此授權適用於本儲存庫的專案原始碼、文件、圖示，以及本專案發布的 2.5.0 程式。

你可以依授權條款使用、研究、修改及散布本程式，也可商業使用。散布程式或修改版本時，須遵守保留授權與著作權聲明、提供對應原始碼等要求；散布受此授權涵蓋的修改版本時，亦須依 AGPL v3 授權。若修改程式並讓使用者透過網路與該修改版本互動，須依第 13 條向這些使用者提供取得對應原始碼的機會。單純執行本機程式，不等於必須向全世界公開自己的資料或所有程式。

本程式依授權條款提供，不附帶擔保，包括適售性或特定用途適用性的擔保。以上是摘要，實際權利與義務以 [AGPL v3 完整條文](https://spdx.org/licenses/AGPL-3.0-only.html) 為準。

安裝包包含 `LICENSE.txt`、`授權與原始碼.txt`、C# 與 PowerShell 原始碼及建置腳本。2.5.0 的程式原始碼也可由 [v2.5.0 標籤](https://github.com/yaohjana/DisplaySync/tree/v2.5.0) 取得；授權聲明以本節及包內文件為準。
