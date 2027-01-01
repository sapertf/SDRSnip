<p align="center">
  <img src="SDRSnip.png" width="84" alt="SDRSnip">
</p>

<h1 align="center">SDRSnip</h1>
<p align="center"><a href="README.en.md">English</a></p>

<p align="center"><strong>螢幕維持 HDR，截圖轉成 SDR。</strong><br>
為 Windows 11 設計的輕量截圖與標註工具</p>

<p align="center">
  <a href="https://github.com/sapertf/SDRSnip/releases/latest/download/SDRSnip.exe"><strong>下載 SDRSnip.exe（Windows x64）</strong></a> ·
  <a href="https://github.com/sapertf/SDRSnip/releases">版本紀錄</a> ·
  <a href="https://github.com/sapertf/SDRSnip/issues">回報問題</a>
</p>

## 同一頁，三種截圖

在 Chrome 開啟同一個 B 站影片列表，螢幕全程維持 HDR。前兩張只切換 Windows 剪取工具的「HDR 螢幕快照色彩校正器」。三張原圖已對齊裁切，沒有調色。

**① Windows 剪取工具 · 校正開啟**<br>
網頁的白底變成淺灰，影片封面的暗部也變亮，整體對比降低。

![開啟校正後，白底偏灰的影片列表](comparison/video-on.png)

**② Windows 剪取工具 · 校正關閉**<br>
注意「最多播放」和「最多收藏」的淺灰底消失了。右側封面的粉色上衣有大片亮部變成純白，底下的日期也更難辨認。

![關閉校正後，排序按鈕底色消失，衣服亮部過曝](comparison/video-off.png)

**③ SDRSnip**<br>
白色頁面和淺灰按鈕能分開看清楚，粉色上衣的摺痕和日期也保留下來。

![SDRSnip 保留按鈕底色、封面細節與日期文字](comparison/video-sdrsnip.png)

<details>
<summary>查看實測色值，以及沒有出現過曝的另一組截圖</summary>

| 影片列表取樣位置 | 校正開啟 | 校正關閉 | SDRSnip |
|---|---|---|---|
| 頁面背景 | `#DCDCDC` | `#FFFFFF` | `#FFFFFF` |
| 灰色按鈕底色 | `#D9DADA` | `#FFFFFF` | `#F6F7F8` |
| 灰色按鈕文字 | `#60656C` | `#868D96` | `#61666D` |
| 藍色按鈕底色 | `#06ABE8` | `#00EDFF` | `#00AEEC` |

同一台電腦的[自製評論測試頁](comparison/comments.html)使用相同淺灰色。這次關閉校正後，回覆底色仍是 `#F6F7F8`，八格灰階也都和 SDRSnip 相同。過曝沒有在每個頁面出現。

| 校正開啟 | 校正關閉 | SDRSnip |
|---|---|---|
| ![校正開啟](comparison/test-on.png) | ![校正關閉](comparison/test-off.png) | ![SDRSnip](comparison/test-sdrsnip.png) |

</details>

## 為什麼做 SDRSnip？

開啟 Windows HDR（高動態範圍）後，螢幕上的網頁看起來很正常，截圖貼到聊天視窗裡，白底上的淺灰色按鈕和分隔線卻幾乎消失了。

這是我們使用 Windows 內建剪取工具時遇到的問題。在部分 HDR 顯示設定下，關閉「HDR 螢幕快照色彩校正器」時，截圖容易過曝。開啟校正後，亮部細節雖然回來了，整張圖卻可能偏暗，紅色、橘色等顏色也顯得過於鮮豔。

**SDRSnip 就是為了改善這個落差而做的。** 它會分別讀取每台螢幕的顯示狀態，依照 Windows 設定的 SDR 參考白亮度換算 HDR 畫面，再輸出一般應用程式能使用的 SDR（標準動態範圍）圖片。截圖前不用切換顯示模式，截完就能直接貼到聊天視窗或文件。

這套轉換優先照顧網頁、桌面介面和一般圖片。真正的 HDR 影片或遊戲可能含有超出 SDR 範圍的高光，轉換後部分亮部細節仍可能合併。

## 三步完成截圖

1. 下載並執行 **SDRSnip.exe**，程式會常駐在工作列的通知區域。
2. 按 **Win + Shift + D** 拖曳框選，放開滑鼠就會複製到剪貼簿。按 **Esc** 可取消。
3. 用 **Ctrl + V** 直接貼上。需要標註時，點一下右下角的 Windows 通知即可開啟編輯器。

預設不會自動儲存圖片。若編輯器已開啟，新截圖會在同一個視窗中取代上一張。要保留舊圖，請先按 **Ctrl + S** 另存新檔。

## 截圖後，直接在圖上說明

![SDRSnip 編輯器使用圓圈、直線和文字標示範例圖表的最高點](preview.png)

| 功能 | 可以做什麼 |
| --- | --- |
| 跨螢幕框選 | 一次截取多台螢幕，保留原始像素與桌面排列。不同解析度形成的空缺可用 PNG 保留透明。 |
| 畫筆與圖形 | 用畫筆、螢光筆、直線、矩形和橢圓標出重點，可調整顏色、粗細或用橡皮擦移除。 |
| 文字標註 | 變更字型、大小、粗體與斜體。用手形工具拖曳標註，雙擊文字即可修改。 |
| 剪貼簿 | 編輯後可自動複製整張圖片，也可反覆按 Ctrl + C，視窗會保持開啟。 |
| 另存新檔 | 支援 PNG、JPEG、BMP、TIFF 和 GIF，可設定預設格式與 JPEG 品質。 |
| 編輯介面 | 支援深色與淺色模式、圖片右鍵選單、滾輪縮放、中鍵平移和 F11 全螢幕。 |

## 語言與快捷鍵

在「設定」選擇語言，或保留「跟隨 Windows」。支援繁體中文、簡體中文、英文、日文、韓文、法文、德文、西班牙文、葡萄牙文、義大利文與俄文。沒有相符翻譯時使用英文。

在「截圖快捷鍵」選擇組合鍵及字母、數字或 F1 至 F11，按「儲存」立即生效。若新組合已被占用，舊快捷鍵仍會保留。按「還原預設」再儲存，即可回到 **Win + Shift + D**。

## 常用快捷鍵

| 快捷鍵 | 操作 |
| --- | --- |
| Win + Shift + D | 預設全域框選截圖 |
| Ctrl + N | 從編輯器新增截圖 |
| Ctrl + C / Ctrl + S | 複製整張圖片 / 另存新檔 |
| Ctrl + Z / Ctrl + Y | 復原 / 重做 |
| V / P / H / E | 移動 / 畫筆 / 螢光筆 / 橡皮擦 |
| L / R / O / T | 直線 / 矩形 / 橢圓 / 文字 |
| 0 / F11 | 符合視窗 / 切換全螢幕 |

## 使用須知

- **適用環境**　Windows 11 x64。單一 EXE，使用 Windows 內建的 .NET Framework。建議將檔案放在固定位置，再到「設定」開啟登入時啟動。
- **收不到通知**　可從通知區域的 SDRSnip 圖示按右鍵，選擇「標註最近的截圖」。背景快速截圖會在記憶體中暫存最近一張約五分鐘。
- **圖片隱私**　截圖和編輯都在本機完成，SDRSnip 不會主動上傳圖片。若已啟用 Windows 剪貼簿歷程記錄或跨裝置同步，複製的圖片會受該設定影響。
- **更新**　先從通知區域選擇「結束」，再用新版 EXE 取代舊檔。發行頁提供 SHA-256 校驗值供核對。
- **問題回報**　若遇到色彩異常，請附上螢幕解析度、縮放比例、HDR 開關與 SDR 內容亮度設定，並說明在哪個應用程式查看截圖。

## 原始碼與授權

從 v1.4.0 起提供[程式原始碼](src/SDRSnip.cs)與[建置腳本](build.ps1)。請下載對應版本的原始碼，在 Windows 11 x64 使用 64 位元 PowerShell 7，於專案根目錄執行 `./build.ps1`。腳本使用本機編譯器，輸出 `build/SDRSnip.exe` 與 SHA-256 校驗值。編譯器及系統參考檔版本不同時，校驗值可能不同。

**自 v1.4.1 起採雙授權。** 可依 [GNU GPL 第 3 版](LICENSE)（GPL-3.0-only）使用、修改及散布，包含商用及收費發行。依 GPL 散布執行檔須依條款提供對應原始碼。若要閉源發行衍生版，可另洽[商業授權](COMMERCIAL.md)。舊版本請參閱各版本隨附的授權。
