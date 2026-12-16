<p align="center">
  <img src="src/NootBook.Desktop/Assets/NootBook.svg" width="160" height="160" alt="NootBook 標誌">
</p>

<h1 align="center">NootBook</h1>

<p align="center">
  <strong>From Noot to Fluent.</strong> 從模糊發音，到自然表達。<br>
  用你喜歡的影集和電影學語言：邊看邊跟讀、錄下自己的聲音，把值得記住的台詞留下來。
</p>

<p align="center">
  <a href="README.md">English</a> · 繁體中文 · <a href="https://github.com/krisonepiece/NootBook/releases/latest">下載 Windows 版</a>
</p>

<p align="center">
  <img src="docs/images/zh-video-study.webp" alt="影片學習：左邊是疊上字幕的影片，右邊是字幕清單，目前這句的工具就在該句下方">
</p>

## 為什麼是 NootBook

每個人學說話，都是從 **Noot! Noot!** 開始，靠著一遍又一遍地聽和模仿，才說出完整的句子。NootBook 把這個過程搬到真實的台詞上：聽一句、說一句、比一比，練到聽起來自然為止。

- **用真實對話學**　載入影片和字幕，一句一句學，原文和譯文並排顯示，也會直接疊在影片上。
- **跟讀到記住為止**　單句或多句循環、放慢速度，錄下自己的聲音和原音對照。常用操作都有單鍵快捷鍵，按 **?** 就能看全部。
- **留下值得記的**　把整句或選取的字詞做成學習卡，附上意思、用法和出處。
- **少量練習，準時複習**　短短一輪練習，可以暫停、下次接著做；卡片到期時再回來複習，按空白鍵看答案、按 1～4 評分。
- **一切由你掌控**　資料都存在自己的電腦。AI 是選用功能，只在你要求時才會執行。

## 一分鐘上手

安裝並打開 NootBook，書架上已經有一本 **Tears of Steel**：兩分鐘的科幻短片，附英文和繁體中文字幕，以及用 NootBook 的 AI 分析預先做好的學習卡。

1. 在「繼續學習」列按「繼續看」開啟影片學習。第一次使用時，NootBook 會幫你安裝 mpv 播放器。
2. 點任何一句台詞就能跳過去、循環播放、錄音並和原音比較。
3. 打開筆記本瀏覽「學習卡」，再按「練習」做一輪。

| 書架 | 學習卡 | 練習 |
| --- | --- | --- |
| <img src="docs/images/zh-library.webp" alt="書架上的「繼續學習」列與 Tears of Steel 筆記本"> | <img src="docs/images/zh-study-cards.webp" alt="學習卡：左邊是卡片清單，右邊是選取卡片的意思、來源台詞與用法"> | <img src="docs/images/zh-practice.webp" alt="練習題目"> |

## 用自己的影片學

1. 按「建立筆記本」，加入原文字幕（SRT 或 WebVTT）、選用的翻譯字幕和影片，再填寫筆記本資訊。影片內嵌的字幕也可以直接用，原文與翻譯放反了按一下就能對調。
2. 只有影片？選「產生字幕」，用 whisper.cpp 在自己的電腦上轉錄。
3. 在「字幕編輯」修正台詞、對齊翻譯、尋找與取代，並一次清掉括號說明、角色名稱、音樂符號和格式標籤，都可以復原與重做。
4. 影集可以從「建立筆記本」選單的「批次匯入影集」一次加入。影集的每一集或課程的每個單元會在書架上整理在一起，依季或章節切換。

## 選用 AI

在「設定 → AI 供應商」連接 Gemini、OpenAI、Claude、Ollama 或任何 OpenAI 相容端點，使用你自己的 API 金鑰。AI 可以從整本筆記本建議學習卡、補上翻譯、補全卡片內容，或在看影片時解釋字詞和整句：意思、原形、用法、句型和新例句，一鍵存成學習卡。送出前會先顯示預估用量，而且只會傳送字幕文字，影片、錄音和學習紀錄都不會離開你的電腦。

## 安裝

NootBook 支援 **Windows 10 與 11（x64）**。

1. 從[最新版本](https://github.com/krisonepiece/NootBook/releases/latest)下載 **`NootBook.Desktop-win-Setup.exe`**。
2. 執行安裝檔。安裝檔目前還沒有程式碼簽章，Windows 可能會顯示 SmartScreen 提示，請選「其他資訊 → 仍要執行」。

不想安裝的話，可以改下載 **`NootBook.Desktop-win-Portable.zip`**，解壓縮後執行資料夾裡的 `NootBook.exe`。輔助工具在第一次需要時才下載，App 內會顯示下載進度：

| 工具 | 用途 |
| --- | --- |
| mpv | 影片學習的播放器 |
| FFmpeg | 為學習卡擷取原音片段 |
| whisper.cpp | 在自己的電腦產生字幕 |
| Piper | 離線朗讀卡片 |

NootBook 啟動時會到 GitHub Releases 檢查新版本，有新版時視窗上方會出現通知；也可在「設定 → 更新與關於」手動檢查，或關閉自動檢查。

## 分享與備份

| 檔案 | 用途 |
| --- | --- |
| `.pinpack` | 分享筆記本：字幕、學習卡與封面，可選擇附上原音片段。不含影片與本機路徑，對方連結自己的影片即可。 |
| `.nootbackup` | 把收藏、筆記、複習紀錄和練習進度搬到另一台電腦 |

## 參與開發

歡迎回報問題和提交 Pull Request。[回報問題](https://github.com/krisonepiece/NootBook/issues)時，請附上 App 版本、Windows 版本和重現步驟，並避免附上 API 金鑰、個人資料或受版權保護的字幕。

從原始碼建置請參閱[開發指南](docs/development.zh-Hant.md)，專案方向請參閱[開發計畫](docs/plan.md)。

## 授權

NootBook 採用 [MIT 授權](LICENSE)。第三方套件、選用工具與範例素材的授權列在 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

範例片段取自《Tears of Steel》，(CC) Blender Foundation，[mango.blender.org](https://mango.blender.org)，採 [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/) 授權，詳見 [samples/tears-of-steel](samples/tears-of-steel/ATTRIBUTION.md)。
