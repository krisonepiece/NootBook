# 開發與發佈指南

[English](development.md) · [回到 README](../README.zh-Hant.md)

## 環境需求

- 安裝檔建置使用 Windows x64。
- [global.json](../global.json) 指定的 .NET 10 SDK。
- PowerShell 7（`pwsh`），用於執行安裝檔腳本。
- 網路連線，用於還原 NuGet 套件與固定版本的 Velopack 工具。
- 媒體整合測試需要 FFmpeg 與 ffprobe。

## 執行與測試

在專案根目錄執行：

```powershell
dotnet run --project src/NootBook.Desktop
dotnet build NootBook.slnx -c Release
dotnet test NootBook.slnx -c Release
```

若只想執行不含媒體的測試：

```powershell
dotnet test NootBook.slnx -c Release --filter "Category!=Media"
```

這不代表媒體功能已通過驗證。`NootBook.OfflineRunner` 保留作為不依賴 socket 的備用測試執行器。

## 產生 Windows Release 檔案

在專案根目錄執行：

```powershell
pwsh -File .\scripts\Build-WindowsInstaller.ps1 -Version 1.0.2
```

腳本會依 [.config/dotnet-tools.json](../.config/dotnet-tools.json) 還原 `vpk`，發佈包含更新功能的 Windows x64 程式，再透過 Velopack 打包。安裝包內含所需的 .NET 執行環境；打包後會清除暫存的 publish 資料夾。

產物位置：

```text
artifacts/velopack/1.0.2/
```

| 檔案 | 用途 | 是否上傳 GitHub Release |
| --- | --- | --- |
| `*-Setup.exe` | 提供使用者下載安裝 | 是 |
| `releases.win.json` | 程式檢查更新的索引 | 是 |
| `*-full.nupkg` | 完整的程式更新套件 | 是 |
| `*-Portable.zip` | 免安裝的可攜式版本 | 是 |
| `assets.win.json` | Velopack 的 Release 附件清單 | 是 |

目前腳本不產生差異更新套件。產物資料夾已被 Git 忽略；安裝與更新檔請放在 Release 附件。

## 自動建置（GitHub Actions）

- [`ci.yml`](../.github/workflows/ci.yml)：推送到 `main` 或開 PR 時執行建置與測試，不打包也不發佈。
- [`release.yml`](../.github/workflows/release.yml)：推送 `v` 開頭的 Tag 時，先測試，再打包，最後把五個檔案上傳到一個**草稿** Release。也可以在 Actions 頁面手動執行並輸入版本，這時只打包，檔案留在該次執行的 Artifacts，不會建立 Release。

用 Tag 發佈新版本：

```powershell
git tag -a v1.0.4 -m "NootBook 1.0.4"
git push origin v1.0.4
```

workflow 完成後，到 Releases 打開草稿，填寫版本說明，再按 Publish。草稿在發佈前使用者看不到，也不會觸發程式更新。

## 在 GitHub 手動發佈

不使用 GitHub Actions 時，照下列步驟在本機打包並發佈：

1. 提交本次要發佈的原始碼，包含 `.config/dotnet-tools.json`。
2. 到 [krisonepiece/NootBook 的 Releases](https://github.com/krisonepiece/NootBook/releases) 建立版本，Tag 使用 `v1.0.2`，指向對應的 commit。
3. 上傳同一次打包產生的五個檔案：`*-Setup.exe`、`*-Portable.zip`、`*-full.nupkg`、`releases.win.json` 與 `assets.win.json`，保留產生時的檔名。
4. 填寫版本說明（這版對學習者有哪些改變），發佈為正式版本。目前程式的 `GithubSource` 設為 `prerelease: false`，且不使用 GitHub Token，因此更新來源必須公開。

下次更新時，版本要高於最新的 Release（例如 `1.0.2` 之後用 `1.0.3`），重新打包，再將該次產物一起發佈。已安裝的程式會在啟動時檢查更新，也可在「設定 → 更新與關於」手動檢查。

打包規格可參閱 [Velopack 產物文件](https://docs.velopack.io/packaging/overview)。

## 儲存庫檔案

Git 應保留原始碼、測試、套件鎖定檔、`.config/dotnet-tools.json`、授權聲明（[LICENSE](../LICENSE)、[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)）與 `samples/`。`samples/tears-of-steel/` 是採 CC BY 3.0 的片段、字幕、封面與學習卡，App 會一起打包並在第一次開啟時建立成筆記本；新增範例素材時須確認授權相容，並在同一資料夾附上出處說明。建置產物、安裝檔、本機筆記、個人備份、API 金鑰與 `mf-sample/` 本機字幕由 `.gitignore` 排除。

從目前目錄移除檔案，不會移除舊 commit 中的內容。公開前請確認歷史紀錄沒有私人或不適合公開的範例素材。

專案方向請參閱[開發計畫](plan.md)。
