# 初次上傳到 Private GitHub 儲存庫

本專案儲存庫：https://github.com/yaohjana/DisplaySync 。以下保留最初以 Private 建立與上傳的操作流程；已有遠端與提交時，不需要重新建立儲存庫或重做首次初始化。若要改為 Public，請參考文末步驟。

## 哪些檔案會上傳

| 納入 Git | 原因 |
|---|---|
| `README.md`、`.gitignore`、`.gitattributes`、`docs/` | 專案說明與版本管理規則 |
| `DisplaySync1080/Helper/` | C# 原始碼、建置腳本與程式資訊清單 |
| `DisplaySync1080/DisplaySync1080.ps1` | 顯示校正與安裝核心 |
| `DisplaySync1080/DisplayHelper.exe.config` | .NET 執行與 DPI 設定，不是編譯檔 |
| `DisplaySync1080/Profiles/` | 通用教室部署範本 |
| `DisplaySync1080/Assets/` | 圖示及圖片資源 |
| `DisplaySync1080/Tests/` | 測試程式與驗收清單 |
| 版本檔、使用說明、CMD／BAT 入口 | 保留完整建置與使用所需內容 |

| 排除 Git，但留在本機 | 原因 |
|---|---|
| 所有舊版與目前的 ZIP | 發行產物，不放入原始碼歷史 |
| `DisplayHelper.exe`、測試 EXE、DLL、PDB | 建置產物，可重新產生 |
| `artifacts/`、`dist/` | 測試圖片、日誌、個人機器報告、舊版本與安裝備份 |
| `HelperSettings.xml`、執行日誌、暫存檔 | 個人偏好及執行資料 |
| `.agents/`、`.codex/`、編輯器設定、憑證檔 | 本機工作環境 |

`Profiles/ClassroomDefaults.xml` 是應保留的範本；安裝資料夾根層的 `ClassroomDefaults.xml` 是本機部署副本，已排除。

`.gitignore` 只影響 Git；直接把整個資料夾拖進 GitHub 網頁不會自動套用這些規則。建議使用下列 Git 流程。

## 1. 在 GitHub 建立空白 Private 儲存庫

開啟 [建立儲存庫頁面](https://github.com/new)：

1. Owner 選你的個人帳號。
2. Repository name 填 `DisplaySync`。
3. Description 可填「Windows 教室雙螢幕同步與 1080p 校正工具」。
4. Visibility 務必選 **Private**。
5. 不要勾選初始化 README；`.gitignore` 與 License 選 None。專案已備妥 README 與忽略規則，本專案的 LICENSE 已採用 AGPL-3.0-only，不要由網頁另產生不同授權版本。
6. 按 Create repository，確認名稱旁顯示 **Private**。

GitHub 建議匯入既有本機專案時使用空白儲存庫，以免初始化內容與本機歷史衝突。[官方上傳說明](https://docs.github.com/en/migrations/importing-source-code/using-the-command-line-to-import-source-code/adding-locally-hosted-code-to-github?platform=windows)

## 2. 在本機檢查並建立第一次提交

在本專案根目錄開啟 PowerShell。此資料夾已初始化 Git，不需要再執行 `git init`。

先確認上傳候選檔案：

```powershell
git status --short
git -c core.quotePath=false ls-files --others --exclude-standard
```

確認清單沒有 ZIP、EXE、`artifacts/` 或個人設定後，加入準備好的目錄：

```powershell
git add -- .gitignore .gitattributes README.md docs DisplaySync1080
git diff --cached --stat
git -c core.quotePath=false diff --cached --name-only
```

暫存清單確認無誤，再提交：

```powershell
git commit -m "Initial import: DisplaySync1080 2.5.0 classroom mode"
git branch -M main
```

若 Git 提示缺少提交者資料，使用你自己的名稱與提交用電子郵件設定本專案，再重新提交。想隱藏私人信箱，可使用 GitHub Settings → Emails 顯示的 noreply 地址，不要猜地址。

```powershell
git config user.name "你的提交者名稱"
git config user.email "你的提交用電子郵件"
```

這裡未使用 `--global`，只設定此專案。

## 3. 連接並推送

本機已安裝 GitHub CLI。如未登入，可執行並依指示用瀏覽器登入：

```powershell
gh auth login --hostname github.com --git-protocol https --web
gh auth setup-git
```

以下使用本專案的 HTTPS URL，適用於遠端名稱 `origin` 尚未設定的首次流程：

```powershell
git remote add origin https://github.com/yaohjana/DisplaySync.git
git remote -v
gh repo view yaohjana/DisplaySync --json nameWithOwner,visibility,url
```

先確認帳號、儲存庫名稱正確，且回傳的 visibility 是 `PRIVATE`，再推送：

```powershell
git push -u origin main
```

若 `origin` 已存在，先檢查現有 URL，不要重複新增，也不要強制推送。

## 4. 上傳後檢查

- GitHub 頁面顯示 **Private**，README 可正常閱讀。
- 有原始碼、Profiles、Assets、Tests，沒有 EXE、舊版 ZIP 或安裝備份。
- 本機 `git status` 沒有尚未提交的專案變動。

以後需要分享可直接使用的安裝包時，再建立 Release 並將對應版本 ZIP 作為附件；不要對 ZIP 使用 `git add -f`。目前的原始碼需先建置，GitHub 自動產生的原始碼 ZIP 並不是安裝包。

Private／Public 可在儲存庫設定中管理。[GitHub 可見性說明](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/managing-repository-settings/setting-repository-visibility)

## 改為 Public 與 AGPL-3.0-only

1. 確認根目錄的 LICENSE、README 授權聲明及安裝包內的 LICENSE.txt 均已備妥。
2. AGPL-3.0-only 允許依條款使用、修改、散布及商業利用；提供程式時須遵守對應原始碼等義務。修改版供網路互動時也須遵守第 13 條。完整條文以 LICENSE 為準。
3. 檢查所有提交紀錄的作者與信箱；公開會連同既有歷史、標籤及 Release 一起公開。只修改以後的 Git 作者信箱，不會移除先前提交中的信箱。
4. 開啟儲存庫 Settings → General → Danger Zone → Change repository visibility，選擇 Public。
5. 依 GitHub 畫面確認影響並輸入要求的儲存庫名稱，完成變更。
6. 使用未登入的瀏覽器確認 README、LICENSE、原始碼與 Release 安裝包皆可取得。

公開後，他人可能下載或 fork；之後改回 Private，不能收回已被他人取得的副本。已合法授出的 AGPL 權利也不能僅靠改回 Private 撤回。改為 Public 不會自動添加授權，因此 LICENSE 與明確的 only 版本聲明都需保留。

參考：[GitHub 儲存庫可見性](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/managing-repository-settings/setting-repository-visibility)、[AGPL-3.0-only](https://spdx.org/licenses/AGPL-3.0-only.html)。