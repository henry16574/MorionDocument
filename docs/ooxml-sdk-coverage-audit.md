# Morion.Document vs. Open XML SDK 3.5.1 覆蓋率與能力稽核報告

> **版本狀態**：**Post-Wave-3 實證現況**（已完成 Wave 1 + Wave 2 + Wave 3 全線 OOXML SDK 對齊補強，並通過跨儲存庫驗證、打包與 NativeAOT 閘門）。  
> **稽核基準**：`DocumentFormat.OpenXml` + `DocumentFormat.OpenXml.Framework` **3.5.1**（`lib/net46` 與 `lib/net10.0` 具相同 Schema 元資料：`4,119` 個具體 `OpenXmlElement` 類別、`125` 個具體 `OpenXmlPart` 子類，以及 `2` 個 `DataPart` 型別）。  
> **受檢對象**：`Morion.Document`（純 `.NET 10` 零外部相依、零 `unsafe`、NativeAOT 相容之無頭文件引擎，執行期不依賴 Open XML SDK；核心原始碼位於 `src/Morion.Document/`）。  
> **稽核範圍**：WordprocessingML（`.docx` / `.dotx` / Flat OPC `.xml`）、SpreadsheetML（`.xlsx` / `.xltx`）、PresentationML（`.pptx` / `.potx` / `.ppsx` / `.sldx` / `.thmx`）與共用圖表／SmartArt／OMML／封裝引擎。

---

## 1. 總覽與三階段演進量化對照（Baseline → Wave 2 → Wave 3）

### 1.1 現況核心結論

經過三波系統化補強（Wave 1 核心 P0 止血與基礎設施、Wave 2 現代 Office 擴充與進階分析、Wave 3 全離線非巨集 Part 與 Read ≡ Write 對等補齊），`Morion.Document` 現已達成**三大 OOXML 格式全離線非巨集能力覆蓋**、**高度 Read ≡ Write 對等**與 **`0` `OpenXmlValidator` Schema 錯誤（`Office2021` / `Microsoft365`）**：

- **PresentationML PPT 專屬 Parts 達 `16 / 16`（`100.0%`）Write & Read（`0` stubs）**：涵蓋全部 16 個簡報專屬 `OpenXmlPart`（含 `SlideSyncDataPart`、完整 `ViewPropertiesPart`、`PresentationPropertiesPart`、真實 `TableStylesPart`、`HandoutMasterPart`、傳統與 `p188` 現代註解及 `UserDefinedTagsPart`），全部簡報可達 Part 達 **`38 / 53`（`71.7%`）Write / `37 / 53`（`69.8%`）Read**。
- **WordprocessingML 達 `41 / 58`（`70.7%`）Write / `38 / 58`（`65.5%`）Read**：核心 `w:*` 讀取標籤由 `52 → 261`（**`92.2%` Read/Write 對等度**，寫入 `283`、聯集 `328`），`wp:*` 寫入與聯集達 **`100%`**（`19/19`），封面屬性 `cppr:*` 讀寫皆達 **`100%`**（`7/7`），任務 `t:*` 聯集達 **`78.9%`**（`15/19`）。
- **SpreadsheetML 達 `53 / 83`（`63.9%`）Write / `46 / 83`（`55.4%`）Read**：核心 `x:*` 讀取標籤由 `39 → 176`（**`85.9%` Read/Write 對等度**，DOM 寫入 `205`、聯集 `229`），繪圖 `xdr:*` 聯集達 **`97.2%`**（`35/36`），富資料型別 `xlrd`/`xlrd2`/`xlrdwi` 寫入與聯集達 **`71.4%`**（`35/49`），Excel 擴充族群聯集達 **`169 / 355`（`47.6%`）**。
- **共用圖表與 SmartArt 跨三格式全線接線**：共用圖表核心 `c:*` 讀取由 `0–28 → 116`（**`85.9%` Read/Write 對等度**，寫入 `135`、聯集 `152`）；擴充圖表 `cx:*` / `cs:*` / `cdr:*` 聯集達 **`84` 標籤**（含 `cs:*` `74.5%`、`cdr:*` `37.9%`）；SmartArt `dgm:*`（`28/73`）/ `dsp:*`（`11/16`）已完整接線至 **Word + Excel + PowerPoint** 三大格式之寫入、讀取與節點文字更新。
- **未涵蓋之 SDK Parts 僅餘安全封鎖與連線／雲端／加密項目**：全部安全封鎖之巨集／VBA／ActiveX 明確拒絕；其餘未觸碰之非巨集 Part 一律透過 `TemplatePackage` 原位元組與原始時間戳無損透傳。

### 1.2 `OpenXmlPart` 覆蓋率三階段演進（Baseline → Wave 2 → Wave 3）

> *直接反射比對 `DocumentFormat.OpenXml` 3.5.1 `lib/net46`（`125` 個具體 `OpenXmlPart` 子類，採用與 Baseline 完全一致之可達 Part 分母計算）。*

| 格式（SDK 可達 Parts） | 主動寫入（Baseline → Wave 2 → Wave 3） | DOM 讀取（Baseline → Wave 2 → Wave 3） | 主動編輯（Baseline → Wave 2 → Wave 3） | 原生建模聯集（Baseline → Wave 2 → Wave 3） |
| :--- | :---: | :---: | :---: | :---: |
| **WordprocessingML** (`58`) | `13` (`22.4%`) → `23` (`39.7%`) → **`41/58` (`70.7%`)** | `6` (`10.3%`) → `21` (`36.2%`) → **`38/58` (`65.5%`)** | `14` (`24.1%`) → `20` (`34.5%`) → **`23/58` (`39.7%`)** | `14` (`24.1%`) → `23` (`39.7%`) → **`41/58` (`70.7%`)** |
| **SpreadsheetML** (`83`) | DOM `14` (`16.9%`) → `29` (`34.9%`) → **`53/83` (`63.9%`)**<br>Stream `5` (`6.0%`) → `6` (`7.2%`) → **`6/83` (`7.2%`)** | `6` (`7.2%`) → `25` (`30.1%`) → **`46/83` (`55.4%`)** | `11` (`13.3%`) → `22` (`26.5%`) → **`34/83` (`41.0%`)** | `16` (`19.3%`) → `29` (`34.9%`) → **`53/83` (`63.9%`)** |
| **PresentationML — 全部** (`53`) | `11+3s` (`20.8%`) → `31+1s` (`58.5%`) → **`38/53` (`71.7%`)** *(`0` stubs)* | `0` (`0.0%`) → `26` (`49.1%`) → **`37/53` (`69.8%`)** | `15` (`28.3%`) → `27` (`50.9%`) → **`31/53` (`58.5%`)** | `15` (`28.3%`) → `32` (`60.4%`) → **`38/53` (`71.7%`)** |
| **PresentationML — PPT 專屬** (`16`) | `6+3s` (`37.5%`) → `14+1s` (`87.5%`) → **`16/16` (`100.0%`)** *(`0` stubs)* | `0` (`0.0%`) → `12` (`75.0%`) → **`16/16` (`100.0%`)** | — | **`16/16` (`100.0%`)** |

*註：表內 `+3s` / `+1s` 代表早期靜態空存根（Stub）Part；Wave 3 後 PresentationML 所有存根均已全面替換為完整讀寫模型（`0` stubs）。*

### 1.3 唯一 `OpenXmlElement` 標籤覆蓋率三階段演進（Baseline → Wave 2 → Wave 3）

> *直接反射比對 `DocumentFormat.OpenXml` 3.5.1 `lib/net46`（`4,119` 個具體 `OpenXmlElement` 類別，依命名空間族群統計唯一 XML 標籤數）。*

| 格式 | 命名空間族群（SDK 唯一標籤數） | 寫入（Baseline → Wave 2 → Wave 3） | 讀取（Baseline → Wave 2 → Wave 3） | 聯集（Baseline → Wave 2 → Wave 3） |
| :--- | :--- | :---: | :---: | :---: |
| **Word** | Core `w:*` (`603`) | `121` (`20.1%`) → `221` (`36.7%`) → **`283` (`46.9%`)** | `52` (`8.6%`) → `147` (`24.4%`) → **`261` (`43.3%`)** *(+114；`92.2%` R/W 對等)* | `160` → `237` → **`328` (`54.4%`)** |
| **Word** | Word Ext `w14..w16*` / `wps` / `wpg` (`157`) | `0` → `34` (`21.7%`) → **`34` (`21.7%`)** | `0` → `25` (`15.9%`) → **`29` (`18.5%`)** | `0` → `39` → **`42` (`26.8%`)** |
| **Word** | Drawing `wp:*` (`19`) / 書目 `b:*` (`75`) | `wp`: `11` → **`19` (`100%`)**<br>`b`: `0` → **`19` (`25.3%`)** | `wp`: `0` → `9` → **`10` (`52.6%`)**<br>`b`: `0` → `11` → **`12` (`16.0%`)** | `wp`: **`100%`**<br>`b`: **`25.3%`** |
| **Word** | Tasks `t:*` (`19`) / CoverPage `cppr:*` (`7`) | `t`: `0` → `0` → **`13` (`68.4%`)**<br>`cppr`: `0` → `0` → **`7` (`100%`)** | `t`: `0` → `0` → **`13` (`68.4%`)**<br>`cppr`: `0` → `0` → **`7` (`100%`)** | `t`: **`15` (`78.9%`)**<br>`cppr`: **`7` (`100%`)** |
| **Excel** | Core `x:*` (`383`) | DOM `116` → `186` → **`205` (`53.5%`)**<br>Stream `45` → **`56` (`14.6%`)** | `39` (`10.2%`) → `120` (`31.3%`) → **`176` (`46.0%`)** *(+56；`85.9%` R/W 對等)* | Edit `70` → `100` → **`109`**<br>聯集 **`229` (`59.8%`)** |
| **Excel** | Drawing `xdr:*` (`36`) | `21` → **`34` (`94.4%`)** | `0` → **`19` (`52.8%`)** | **`35` (`97.2%`)** |
| **Excel** | Excel Ext `x14` / `x15` / `xltc` / `xda` / `xlrd*` / `xnsv` (`355`) | `0` → `72` (`20.3%`) → **`112` (`31.5%`)** | `0` → `56` (`15.8%`) → **`126` (`35.5%`)** *(+70)* | `0` → `95` → **`169` (`47.6%`)** |
| **Excel** | ↳ Rich Data `xlrd`+`xlrd2`+`xlrdwi` (`49`) / `xnsv:*` (`11`) | `xlrd*`: `0` → `0` → **`35` (`71.4%`)**<br>`xnsv`: **`5` (`45.5%`)** | `xlrd*`: `0` → `0` → **`25` (`51.0%`)**<br>`xnsv`: **`4` (`36.4%`)** | `xlrd*`: **`35` (`71.4%`)**<br>`xnsv`: **`5` (`45.5%`)** |
| **Shared** | Charts Core `c:*` (`221`) | `69–74` → `116` (`52.5%`) → **`135` (`61.1%`)** | `0–28` → `63–64` (`29%`) → **`116` (`52.5%`)** *(+52；`85.9%` R/W 對等)* | **`152` (`68.8%`)** |
| **Shared** | Chart Ext (`271`：`cx` `113`、`cs` `47`、`cdr` `29`、`c14..16`) | `0` → `32` (`11.8%`) → **`78` (`28.8%`)**<br>(`cx`: `32`、`cs`: **`35` `74.5%`**、`cdr`: **`11` `37.9%`**) | `0` → `20` (`7.4%`) → **`36` (`13.3%`)**<br>(`cx`: **`28` `24.8%`**、`cdr`: **`8` `27.6%`**) | **`84` (`31.0%`)** |
| **PPTX** | Core `p:*` (`212`) | `65` (`30.7%`) → `139` (`65.6%`) → **`152` (`71.7%`)** | `~28` (`13.2%`) → `60` (`28.3%`) → **`84` (`39.6%`)** *(+24)* | **`156` (`73.6%`)** |
| **PPTX** | PPT Ext `p14` / `p15` / `p159` / `p188` (`175`) | `0` → `20` (`11.4%`) → **`40` (`22.9%`)** | `0` → `13` (`7.4%`) → **`33` (`18.9%`)** *(+20)* | **`50` (`28.6%`)** |
| **PPTX** | DrawingML `a:*` (`318`) | `100` (`31.4%`) → `173` (`54.4%`) → **`183` (`57.5%`)** | `~78` (`24.5%`) → `90` (`28.3%`) → **`165` (`51.9%`)** *(+75；`90.2%` R/W 對等)* | **`220` (`69.2%`)** |
| **Shared** | SmartArt `dgm:*` (`73`) / `dsp:*` (`16`) | `dgm`: **`28` (`38.4%`)**<br>`dsp`: **`11` (`68.8%`)** | `dgm`: `7` → **`13` (`17.8%`)**<br>`dsp`: **`2` (`12.5%`)** | `dgm`: **`28` (`38.4%`)**<br>`dsp`: **`11` (`68.8%`)** |
| **Shared** | OMML `m:*` (`124`) | **`52` (`41.9%`)** | **`59` (`47.6%`)** *（已接入 Word 與 PPTX Readers）* | **`59` (`47.6%`)** |

---

## 2. WordprocessingML、SpreadsheetML、PresentationML 與共用引擎完成清單

### 2.1 共用 OOXML 基礎設施、圖表引擎 V3、SmartArt 與 OMML

- **無損封裝與中繼資料基礎設施**
  - **`TemplatePackage` 位元組與時間戳精確保留**（`Templates/TemplateXmlHelpers.cs`）：導入原始位元組快取、ZIP 時間戳保存與 `XObject.Changed` 髒汙追蹤（`MarkDirty` / `IsDirty` / `TryGetOriginalXmlBytes`），未修改之 XML 與二進位 Part 採原位元組直通輸出，徹底避免破壞既有簽章或未知擴充。
  - **完整自訂與擴充屬性**（`Core/OoxmlCustomPropertiesCodec.cs`、`Core/DocumentMetadata.cs`）：全面支援 `CustomFilePropertiesPart`（`docProps/custom.xml`，支援 `String` / `Int32` / `Double` / `Boolean` / `DateTime`）、可自訂 `ExtendedFilePropertiesPart`（`docProps/app.xml`）與無損修補 `CoreFilePropertiesPart`（`PatchCorePropertiesLosslessly`，保留 `cp:lastModifiedBy`、`cp:revision`、`cp:lastPrinted`、`cp:contentStatus`、`cp:version`、`dc:language`、`dc:identifier`）。
  - **純 BCL 零配置保護雜湊**（`Core/OoxmlProtectionCrypto.cs`）：實作堆疊迴圈零配置之 `SHA-512` / `SHA-384` / `SHA-256` 迭代 `spinCount` 雜湊、常數時間驗密與舊版 XOR 雜湊，統一供應 Word / Excel / PowerPoint 保護與修改驗證器。
  - **套件縮圖編解碼**（`Core/OoxmlThumbnailCodec.cs`）：支援 `ThumbnailPart`（`docProps/thumbnail.jpeg` / `.png`），具備零配置格式標頭辨識及防 XXE / ZipSlip / ZipBomb 安全讀取，全線接通 Word / Excel / PowerPoint。
  - **主題套用修復**（`Templates/OoxmlThemeApplier.cs`）：套用顯式色彩與字型時自動清理衝突之 `w:themeColor` / `w:themeTint` / `w:themeShade` / `w:*Theme` 屬性；PowerPoint 端僅原地更新主佈景主題（保留 `a:fmtScheme` / `a:objectDefaults`、不破壞次要主題與母片背景繼承）。
- **共用圖表引擎 V2 + V3（`Charts/`）**
  - **標準與 3D / Surface / OfPie / PivotChart 全線支援**：在原有 7 種 2D 圖表基礎上，完整擴充 `StackedColumn100`、`StackedBar100`、`Scatter`、`Bubble`、`Radar`、`Stock`、`Combo`（含副座標軸 `valAx axPos="r"`、`c:dateAx`、軸上下限／對數刻度／主間隔／數字格式、`c:trendline`、`c:errBars`），以及 Wave 3 新增全部 9 種進階圖表：`Column3D`（`c:bar3DChart`）、`Bar3D`、`Line3D`（`c:line3DChart`）、`Pie3D`（`c:pie3DChart`）、`Area3D`（`c:area3DChart`）、`Surface`（`c:surfaceChart`）、`Surface3D`（`c:surface3DChart`）、`PieOfPie` 與 `BarOfPie`（`c:ofPieChart` + `c:splitPos`），搭配 `c:view3D`、`c:floor` / `c:sideWall` / `c:backWall`、`c:serAx` 與 PivotChart `c:pivotSource`。
  - **內嵌活頁簿與圖表伴隨 Part**：透過 `ChartEmbeddedWorkbookBuilder` 輸出 `EmbeddedPackagePart`（`.xlsx`）+ `c:externalData`，使 PowerPoint 與 Word 圖表支援原生「編輯資料」；並新增 `ChartStyleXmlWriter` 產出 `ChartStylePart`（`cs:chartStyle`）、`ChartColorStylePart`（`cs:colorStyle`）與 `ChartDrawingPart`（`c:userShapes` + `cdr:relSizeAnchor` / `cdr:sp`）。
  - **Office 2016+ 擴充圖表（`ExtendedChartPart` / `cx:*`）**：`ExtendedChartXmlWriter` / `ExtendedChartXmlReader` 完整支援 6 種現代圖表（`Waterfall`、`Treemap`、`Sunburst`、`Histogram`、`BoxWhisker`、`Funnel`），且接入 Word / Excel / PowerPoint 建構、讀取與匯出。
  - **高度 Read ≡ Write 對等**：`OoxmlChartReader` 完整讀回全部 19+ 種圖表類型、`View3D`、`PivotSource`、`OfPieSplitPosition`、`PrimaryAxes` / `SecondaryAxes`、系列填色／趨勢線／誤差線／平滑／爆炸／氣泡大小與 `ReadUserShapes`（`c:*` Read/Write 對等度達 **`85.9%`**）。
- **跨三格式 SmartArt 引擎（`Diagrams/`）與 OMML（`Math/`）**
  - **SmartArt（`dgm:*` ×5 Part + `dsp:drawing`）**：支援 `BasicProcess`、`BasicCycle`、`Hierarchy`、`BasicBlockList`、`BasicRelationship` 共 5 種版面之完整 5-Part 輸出（`DiagramDataPart`、`DiagramLayoutDefinitionPart`、`DiagramColorsPart`、`DiagramStylePart`、`DiagramPersistLayoutPart`）、`SmartArtXmlCodec.ReadDiagram` 完整樹狀與備援圖案讀取，以及 `dgm:dataModel` + `dsp:drawing` 雙軌文字更新，全面接通 **Word + Excel + PowerPoint**。
  - **OMML 數學（`m:*`）**：寫入 `52/124`、解碼 `59/124`（含雙向 LaTeX 往返），並全面接入 `WordDocumentReader` 與 `PresentationReader`。

### 2.2 WordprocessingML（`.docx` / `.dotx` / Flat OPC `.xml`）

- **OpenXmlPart 全離線非巨集覆蓋（`41 / 58` Write、`38 / 58` Read）**
  - **結構化內容與資料繫結**：完整 8 類 `w:sdt` 內容控制項（純文字、富文字、下拉／組合方塊、日期、圖片、`w14:checkbox`、`w15:repeatingSection`、`w:alias` / `w:tag` / `w:lock` / `w:dataBinding`）、`CustomXmlPart` + `CustomXmlPropertiesPart`、舊版表單 `w:ffData`（`textInput` / `checkBox` / `ddList`）與 `WordTemplateEditor.SetContentControlValue` / `SetContentControlChecked` 同步更新。
  - **多節版面、頁首頁尾與文件保護**：支援每節獨立 `First` / `Even` / `Default` 頁首頁尾（`w:titlePg`、`w:evenAndOddHeaders`、`linkToPrevious`）、多欄 `w:cols`、頁面框線 `w:pgBorders`、起始頁碼與格式 `w:pgNumType`、行號 `w:lnNumType`、`w:paperSrc`、垂直對齊 `w:vAlign`、裝訂線 `gutter`，以及 SHA-512 `w:documentProtection`、`w:writeProtection`、`w:formProt` 與 `w:permStart` / `w:permEnd` 可編輯區段。
  - **現代協作與註腳／附註**：支援現代執行緒與已解決註解（`WordprocessingCommentsExPart`、`WordprocessingCommentsIdsPart`、`WordCommentsExtensiblePart`、`WordprocessingPeoplePart`、`w14:paraId`）、富文字多段落 `FootnotesPart` / `EndnotesPart` 與 `w:footnotePr` / `w:endnotePr` 設定。
  - **完整樣式、表格、排版與繪圖**：自訂段落／字元／表格樣式（含 `w:tblStylePr`）、寫入端巢狀表格、`w:tblStyle` / `w:tblLook` / `w:tblpPr` / `w:trHeight` / 單邊與斜線儲存格框線 / `w:tblCaption` / `w:tblDescription` / `w:tblCellSpacing` / `w:tcFitText` / `w:noWrap` / `w:tcPr/w:textDirection` / `w:bidiVisual` / `w:tblInd` / `w:tblPr/w:jc`；自訂編號格式與圖片項目符號（`w:lvlOverride` / `w:startOverride` / `w:numPicBullet`）；定位點 `w:tabs`、`w:contextualSpacing`、`w:mirrorIndents`、`w:kinsoku`、`w:kern` / `w:position` / `w:w` / `w:em` / `w:emboss` / `w:imprint` / `w:outline` / `w:shadow` / `w:specVanish` / `w:noProof`、全套 `w:settings`（`w:docVars`、`w:compat`、`w:proofState`、`w:zoom`、`w:view`、`w:trackRevisions`、`w:defaultTabStop`、`w:hyphenationZone`、`w:bookFoldPrinting`、`w:mirrorMargins`、`w:updateFields` 等）；通用功能變數 `AddField`；浮動 `wp:anchor`（全文繞圖模式 + `a:srcRect` 裁切）、`mc:AlternateContent`（`wps:wsp` / `wps:txbx` / `wpg:wgp` + VML 備援）與 `w14:glow` / `w14:shadow` / `w14:reflection`。
  - **離線專有 Part 與跨格式圖表／SmartArt**：`FontTablePart` + ECMA-376 Part 2 §14.2.7 混淆字型 `FontPart`（`WordFontObfuscator` 零配置 32-byte 反向 GUID XOR 與讀回自動解混淆）、`AlternativeFormatImportPart`（`w:altChunk` HTML/RTF/DOCX/PlainText）、`MailMergeRecipientDataPart` + `w:mailMerge`、書目 `b:Sources`、`GlossaryDocumentPart`、`DocumentTasksPart`（`t:*`）、`WebSettingsPart`、`StylesWithEffectsPart`、`WordprocessingPrinterSettingsPart`、封面屬性 `cppr:*`、`w:smartTag`、`ThumbnailPart`，以及 Word 端 SmartArt、ChartEx 與 Chart V2/V3（含內嵌 `.xlsx` 與樣式／繪圖 Part）。
- **已徹底解決之 P0 往返／合併／讀取問題**
  - `WordDocumentMerger` 完整保留第 `2..N` 份來源文件之 `<w:sectPr>` 與各節頁首尾、衝突 `styleId` 自動重映射、安全保留 `customXml` 並排除 `w16cex` 重複複製。
  - `WordTemplateEditor` 支援分節與變體 `SetHeader` / `SetFooter`（不覆寫多節並清理孤兒元素）、`SetMetadata` 無損修補 `docProps/core.xml`、`SetBackgroundColor` 清除衝突主題屬性、`AppendTableRows` 保留超連結／Run 並正確展開 `gridSpan`。
  - `WordTrackChangesService` 完整列舉全部 7 種 `*PrChange`、`w:pPr/w:rPr/w:ins|del` 與 `MoveFrom` / `MoveTo`；`RecordTrackedParagraphChange` 已原地保留行內 `<w:hyperlink>` 與 `<w:sdt>` 包裝。
  - `WordDocumentReader` 達成 **`92.2%` `w:*` Read/Write 對等度**（`261` / `283`），完整讀回註腳、章節附註、清單、SDT、圖片與裁切、圖案與文字方塊、欄位碼、OMML 方程式、SmartArt、圖表、保護、書目、郵件合併與所有 Wave 3 Part（維持既有 `FullText` 100% 向後相容，並以 `AllText` 提供全文萃取）。

### 2.3 SpreadsheetML（`.xlsx` / `.xltx`）

- **OpenXmlPart 全離線非巨集覆蓋（`53 / 83` Write、`46 / 83` Read）**
  - **525 函式 Excel 365 引擎與相容寫出層**：內建 525 函式（506 完整離線 + 19 決定性離線 Stub），`ExcelFormulaXmlCompatibility` 透過 `FrozenSet<string>` 零配置快路徑於寫出時補齊 `_xlfn.` / `_xlws.` / `_xlpm.` 相容前綴，並統一以 `xl/metadata.xml` 輸出 `XLDAPR` 動態陣列（`c/@cm="1"` + `xda:dynamicArrayProperties`）與 `XLRICHVALUE` 富資料指標（`c/@vm="1..N"`），徹底消除 Excel 365 `#NAME?` 與舊版 CSE 凍結問題；同時支援外部活頁簿參照（`[1]Sheet1!A1` / `'C:\Dir\[Book1.xlsx]Sheet1'!A1`）解析與快取求值。
  - **富資料型別（7+1 個 `RdRichValue*` Part）**：完整讀寫 `rdrichvalue.xml`、`rdrichvaluestructure.xml`、`rdRichValueTypes.xml`、`rdarray.xml`、`rdsupportingpropertybag.xml`、`rdsupportingpropertybagstructure.xml`、`richStyles.xml` 與 `rdRichValueWebImage.xml`（支援離線 base64 data URI 圖片往返），`xlrd`+`xlrd2`+`xlrdwi` 覆蓋率達 **`71.4%`**（`35/49`）。
  - **協作、分析、視覺化與進階離線 Part**：傳統註解（`WorksheetCommentsPart` + `VmlDrawingPart`）與現代執行緒註解（`WorksheetThreadedCommentsPart` + `WorkbookPersonPart`）、Rich Text 儲存格（`<si><r><rPr>`）、走勢圖 `x14:sparklineGroups`、切片器（`SlicersPart` / `SlicerCachePart`）、時間軸（`TimeLinePart` / `TimeLineCachePart`）、進階樞紐分析表（全部 11 種彙總、`showDataAs`、計算欄位、`fieldGroup` / `rangePr`、`Compact` / `Outline` / `Tabular` 版面與 DOM 讀取）、PivotCharts（`c:pivotSource`）、`ChartsheetPart`、3D/Surface/OfPie/ChartEx 與 Chart 樣式／繪圖 Part、Excel 端 SmartArt（`dgm:*` ×5）、進階繪圖（`xdr:sp` / `xdr:cxnSp` / `xdr:grpSp` / `absoluteAnchor` / `colOff` / `rowOff` / `editAs`）、`ExternalWorkbookPart`、`ConnectionsPart`、`QueryTablePart`、`CustomXmlMappingsPart`（`xl/xmlMaps.xml`）、`SingleCellTablePart`、`WorksheetSortMapPart`、`VolatileDependenciesPart`、`NamedSheetViewsPart`（`xnsv:*`）、`SpreadsheetPrinterSettingsPart`、`EmbeddedObjectPart`（`oleObjects`）與 `ThumbnailPart`。
  - **完整核心試算表與串流升級**：全套條件式格式（`iconSet` / `top10` / `aboveAverage` / `duplicateValues` / `uniqueValues` / `timePeriod` / `containsBlanks` / `beginsWith` / `endsWith` / `stopIfTrue` / 自訂 `cfvo` + `x14:conditionalFormattings`）、`x14:dataValidations` 跨表驗證、AutoFilter 篩選準則與 `sortState`、Table 合計列／計算欄／無標題列、SHA-512 `sheetProtection` / `workbookProtection` / `protectedRanges`、完整樣式（`gradientFill`、全 19 種 `patternFill`、全 13 種框線與斜線、`strike` / `vertAlign` / `scheme` / `textRotation` / `indent` / `shrinkToFit` / `readingOrder`、具名 `cellStyles`、自訂 `tableStyles`）、列印與分頁（`headerFooter` odd/even/first、`printOptions`、`rowBreaks` / `colBreaks`、`_xlnm.Print_Area` / `_xlnm.Print_Titles`、`scale` / `pageOrder` / `blackAndWhite` / `draft`）、隱藏與大綱群組、`calcPr` / `workbookPr` / `workbookView` / `sheetPr` / `sheetFormatPr` / `sheetCalcPr` / `ignoredErrors` / `scenarios` / `customSheetViews` / `dataConsolidate` / `phoneticPr` / `cellWatches` / 工作表背景圖 `picture`；`StreamingWorkbookWriter` 同步升級支援 `.xltx`、去重 `RegisterStyle`、欄寬、凍結窗格、AutoFilter、`<dimension>` 與動態陣列 `cm="1"`。
- **已徹底解決之 P0 往返／損毀／讀取問題**
  - 凡經 `WorkbookTemplateEditor`、`SpreadsheetFormulaEvaluator` 或 `WorkbookMerger` 異動後一律自動移除過期 `xl/calcChain.xml`（含關聯與內容型別），消除 Excel 修復警告。
  - 保留 1×1 傳統 CSE `t="array"` / `ref`；`WorkbookTemplateEditor.Save()` 支援可控重算（`RecalculateFormulasOnSave`）並對外部參照與離線 Stub 保留原始有效快取 `<v>`。
  - 修正 `StyleRange`（合併既有 `xf` 並對樣式表去重）、`SetCellValue(DateTime)`（自動套用日期 `numFmt`）、`SetWatermark`（保留其餘頁首尾）、共用公式主格覆寫前自動實體化從屬格、`AddSheet` 完整複製 PivotTable／註解／Rich Text、`DeleteSheet` 清理孤兒 `pivotCaches`，以及行列增刪時同步移位繪圖錨點、傳統註解＋VML、執行緒註解、分頁符、凍結窗格與保護範圍。
  - `WorkbookReader` 與 `StreamingWorkbookReader` 補齊 `fonts` / `fills` / `borders` / `alignment` / 主題與索引色、Rich Text、`sharedPhonetics`、超連結、資料驗證、AutoFilter / Sort、SheetViews、保護、列印、註解、圖表、樞紐分析表、SmartArt 與 Rich Data（`x:*` Read/Write 對等度達 **`85.9%`**）。

### 2.4 PresentationML（`.pptx` / `.potx` / `.ppsx` / `.sldx` / `.thmx`）

- **16 / 16（`100.0%`）PPT 專屬 `OpenXmlPart` Write & Read（`0` stubs）與 `38 / 53`（`71.7%`）全簡報覆蓋**
  - **結構化 `PresentationReader` 與統一繼承解析器**：新增 `MorionDocument.ReadPresentation` DOM API（對齊 `WordDocumentReader` / `WorkbookReader`）與跨 `slide → slideLayout → slideMaster` 之共用 `PresentationPlaceholderResolver`（解析 `<a:xfrm>` 座標／旋轉／翻轉、`<p:bg>`、`<p:style>`、`<a:prstGeom>`、`clrMap` / `clrMapOvr`、`ThemeOverridePart`、`lstStyle` / `txStyles` 與 `<p:sld show="0">` 隱藏旗標），並全面接通 `PresentationReader`、HTML / PDF / C# 匯出與 `OoxmlPackageInspector`。
  - **全部 16 個 PPT 專屬 Part 零存根實作**：`PresentationPart`、`SlidePart`、`SlideLayoutPart`、`SlideMasterPart`、`NotesSlidePart`、`NotesMasterPart`、`HandoutMasterPart`、`PresentationPropertiesPart`（完整 `p:showPr` 展臺／循環／範圍）、`ViewPropertiesPart`（完整 `normalViewPr` / `slideViewPr` + 參考線 / `sorterViewPr` / `notesViewPr` / `gridSpacing` / `lastView`）、`TableStylesPart`（3 組完整 `a:tblStyle` 定義）、`SlideCommentsPart`、`CommentAuthorsPart`、`PowerPointCommentPart`（`p188`）、`PowerPointAuthorsPart`（`p188`）、`UserDefinedTagsPart`（`p:tagLst`）與 `SlideSyncDataPart`（`p:sldSyncPr`）。
  - **核心 DrawingML / PresentationML 與現代 PowerPoint 擴充**：
    - 圖案與群組：全部 **187 種 `prstGeom`**（`FrozenSet`）+ 自訂路徑 `a:custGeom`、公開 `AddGroup`（`p:grpSp`）、旋轉與翻轉、`a:gradFill` / `a:blipFill` / `a:pattFill` / `a:tile`、圖片裁切 `a:srcRect` 與色調轉換（`a:biLevel` / `a:grayscl` / `a:lum` / `a:duotone` / `a:clrChange`）、複合線條與 `a:custDash`、內陰影／預設陰影／倒影（`a:innerShdw` / `a:prstShdw` / `a:reflection`）、WordArt `a:prstTxWarp`、`a:scene3d` / `a:sp3d`、元件鎖定（`spLocks` / `picLocks` / `grpSpLocks` / `graphicFrameLocks`）與替代文字 `descr`。
    - 文字、表格與連接線：編號清單 `a:buAutoNum`、9 層大綱 `lvl="0..8"`、刪除線／上下標／字距／大小寫／醒目提示／底線樣式（`a:highlight` / `cap` / `spc` / `a:uLn` / `a:uFill`）、動態欄位 `a:fld`、定位點 `a:tabLst`、多欄與直書 `a:bodyPr`、`spAutoFit` / `noAutofit`、RTL；表格儲存格合併（`gridSpan` / `rowSpan` / `hMerge` / `vMerge`）、逐格樣式／斜線框線（`a:lnTlToBr` / `a:lnBlToTr`）與 `a:tableStyleId`；肘形／曲線連接線與吸附錨點（`a:stCxn` / `a:endCxn`）；`a:hlinkHover` / `a:hlinkMouseOver` 與 `ppaction://hlinkshowjump` 互動動作。
    - 切換、動畫、媒體、母片與擴充 Part：**全 21 種 ECMA-376 + 20 種 Office 2010 `p14:*` + 12 種 Office 2013 `p15:prstTrans` + `p159:morph`** 切換效果（皆含 `mc:AlternateContent` 備援）；`p:timing` 進入／強調／結束／移動路徑 `p:animMotion` 與互動觸發器；`MediaDataPart` 音訊／視訊（`a:audioFile` / `a:videoFile` / `p14:media`）；自訂 `SlideMasterPart` / `SlideLayoutPart` / `ThemeOverridePart`、完整 3 層 `a:fmtScheme`、9 層 `p:txStyles`、`a:objectDefaults`、`a:extraClrSchemeLst`、區段 `p14:sectionLst`、自訂放映 `p:custShowLst`、`p:photoAlbum`、`p:custDataLst` 智慧標籤、`p:kinsoku`、SHA-512 `p:modifyVerifier`、`p:hf` 頁首尾、內嵌字型 `FontPart`、`EmbeddedObjectPart`（`p:oleObj`）、`ThumbnailPart`，以及完整 Chart V2/V3（含內嵌 `.xlsx` 與樣式／繪圖 Part）、`ExtendedChartPart`（`cx:*`）、SmartArt（`dgm:*` ×5）與 OMML 讀取。
- **已徹底解決之 P0 往返／合併／匯出問題**
  - `PresentationTemplateEditor`：`DuplicateSlide` 遞迴深複製所有專屬子 Part（圖表、內嵌活頁簿、`chartEx`、備忘稿、註解、SmartArt、標籤、OLE、`themeOverride`）；`DeleteSlide` 迭代清理孤兒 Part 並同步修剪 `p14:sectionLst` 與 `p:custShowLst`；`ReorderSlides` 同步區段；`ToBytes()` 完整保留 `.potx` / `.ppsx` 主內容型別；`ImportGeneratedSlideFromBuilder` 完整保留 `RelSlide`、註解、標籤與媒體。
  - `SingleSlidePackageCodec`：以遞迴全非巨集 Part 複製取代狹隘白名單，消除懸空 `r:id`，並於 `.sldx` → `.pptx` 轉換時保留原始投影片尺寸與自訂母片／版面／主題。
  - `PresentationMerger`：合併傳統 `commentAuthors.xml` 與現代 `authors.xml` 並重映射 `authorId`、合併 `p14:sectionLst`、去重共用媒體，並提供 `keepSourceFormatting` 保留來源母片與版面。
  - HTML / PDF / C# 三大匯出管線全面對齊佔位符繼承、隱藏投影片、漸層／虛線／裁切／SVG／SmartArt／ChartEx 與切換／群組／連接線／合併表格輸出。

### 2.5 公開 C# API 完整對照（XML 標籤 / Part → Builder / Reader / TemplateEditor）

> 本表每一組公開類別、方法與屬性皆已對照 `docs/api-data.js` 實證存在。無專屬 `TemplateEditor` 變更方法之冷門 Part 標註為 **`TemplatePackage 原位元組無損透傳`**（即開啟既有檔案並修改其他 Part 時維持原位元組與原始時間戳保留）。

#### 共用（`Morion.Document.OoxmlCommon` & `Morion.Document.Core`）

| XML 標籤 / `OpenXmlPart` | Builder / Codec / 寫入 API | Reader / 讀取 API | `TemplateEditor` 原地編輯 API |
| :--- | :--- | :--- | :--- |
| `CustomFilePropertiesPart` / `ExtendedFilePropertiesPart`（`docProps/custom.xml`、`app.xml`） | `DocumentMetadata.AddCustomProperty` / `WithCustomProperties` / `WithApplication` / `WithAppVersion` / `WithCompany` / `WithManager` / `WithTemplate` / `WithDocSecurity` / `WithHyperlinkBase`；`OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml` / `WriteExtendedPropertiesXml` | `OoxmlCustomPropertiesCodec.ReadCustomProperties` / `ReadExtendedProperties`；`WordReadDocument` / `WorkbookReadData` / `PresentationReadDocument` 的 `CustomProperties`、`ExtendedProperties` | `OoxmlCustomPropertiesCodec.PatchCorePropertiesLosslessly`；`SetMetadata` / `SetCustomProperty` / `SetExtendedProperties`（三格式 editor 支援） |
| 保護雜湊（SHA-512 `spinCount` / 舊版 XOR） | `OoxmlProtectionCrypto.ComputePasswordHash` / `ComputeLegacyXorHash` / `ComputeLegacyXorVerifier` / `GetWordCryptAlgorithmSid` | `OoxmlProtectionCrypto.VerifyPasswordHash`；`MorionSpreadsheet.VerifyProtectionPassword` | 由各格式 `ProtectSheet` / `ProtectWorkbook` / `WithDocumentProtection` / `WithWriteProtectionPassword` 呼叫 |
| `ThumbnailPart`（`docProps/thumbnail.*`） | `WithThumbnail`（三格式 Builder） | `OoxmlThumbnailCodec.ReadThumbnail` / `ResolveThumbnailPartPath`；`ThumbnailBytes`（三格式 Reader） | `WorkbookTemplateEditor.SetThumbnail`；`PresentationTemplateEditor.SetThumbnail`；Word 端由 `TemplatePackage 原位元組無損透傳` |
| Charts V2/V3（`c:bar3DChart`、`c:line3DChart`、`c:pie3DChart`、`c:area3DChart`、`c:surfaceChart`、`c:surface3DChart`、`c:ofPieChart`、`c:pivotSource`、`c:userShapes`、`cs:chartStyle`、`cs:colorStyle`） | `ChartBuilder.With3DView` / `WithOfPieSplitPosition` / `WithPivotSource` / `AddUserShape` / `WithDefaultStyleParts` / `WithUserShapesRelId` / `AddSecondarySeries`；`ChartStyleXmlWriter.BuildDefaultChartStyleXml` / `BuildDefaultChartColorStyleXml` / `BuildUserShapesXml` | `OoxmlChartReader.Read` / `ReadUserShapes`；`WordReadDocument.Charts`、`WorksheetReadData.Charts` / `ChartUserShapes`、`PresentationReadSlide.Charts` | `TemplatePackage 原位元組無損透傳`（Excel 另可透過 `WorkbookTemplateEditor.AddExtendedChart` 新增擴充圖表） |
| `ExtendedChartPart`（`cx:*`：Waterfall / Treemap / Sunburst / Histogram / BoxWhisker / Funnel） | `ExtendedChartXmlWriter.BuildChartExXml`；三格式 `AddExtendedChart` | `ExtendedChartXmlReader.Read`；`WordReadDocument.ExtendedCharts`、`WorksheetReadData.ExtendedCharts`、`PresentationReadSlide.ExtendedCharts` | `WorkbookTemplateEditor.AddExtendedChart`；Word / PowerPoint 既有 ChartEx 由 `TemplatePackage 原位元組無損透傳` |
| 5-Part SmartArt（`dgm:*` / `dsp:*`） | `SmartArtXmlCodec.BuildParts`；三格式 `AddSmartArt` | `SmartArtXmlCodec.ReadDiagram` / `ReadNodes` / `ExtractPlainTextLines`；三格式 `SmartArtDiagrams` | `SmartArtXmlCodec.UpdateNodeText`；三格式 `UpdateSmartArtNodeText`（`WordTemplateEditor` / `WorkbookTemplateEditor` / `PresentationTemplateEditor`） |
| OMML 數學（`m:*`） | `OmmlXmlCodec.ToOmmlElement` / `ToPresentationAlternateContent`；`AddEquation` | `OmmlXmlCodec.FromOmmlElement` / `ExtractLinearText`；`WordReadDocument.Equations`、`PresentationReadSlide.Equations` | `InsertEquation`（`WordTemplateEditor` / `PresentationTemplateEditor`） |

#### WordprocessingML（`Morion.Document.Wordprocessing`）

| XML 標籤 / `OpenXmlPart` | Builder / 寫入 API | Reader / 讀取 API | `TemplateEditor` 原地編輯 API |
| :--- | :--- | :--- | :--- |
| `w:sdt`（8 類）+ `CustomXmlPart` + `w:ffData` | `WordDocumentBuilder.AddContentControl` / `AddCustomXmlPart` / `AddLegacyFormField` | `WordReadDocument.ContentControls` / `CustomXmlParts` / `LegacyFormFields`；`MorionWord.ReadContentControls` | `WordTemplateEditor.SetContentControlValue` / `SetContentControlChecked`；`MorionWord.UpdateContentControl` |
| 現代執行緒註解（`w15` / `w16cex` / `people`） | `WordDocumentBuilder.AddThreadedComment` / `AddCommentReply` / `AddPerson` | `WordReadDocument.ThreadedComments` / `Comments` / `People`；`MorionWord.ReadThreadedComments` | `WordTemplateEditor.AddCommentReply` / `ResolveComment`；`MorionWord.ReplyToComment` / `ResolveComment` |
| `FontPart` 混淆內嵌字型 | `WordDocumentBuilder.AddEmbeddedFont` / `AddFontTableEntry` / `WithFontTable`；`WordFontObfuscator.Obfuscate` / `FormatFontKey` | `WordReadDocument.EmbeddedFonts` / `FontTable`；`WordFontObfuscator.Deobfuscate` | `TemplatePackage 原位元組無損透傳` |
| `GlossaryDocumentPart`（`word/glossary/document.xml`） | `WordDocumentBuilder.AddGlossaryEntry` | `WordReadDocument.GlossaryEntries` | `TemplatePackage 原位元組無損透傳` |
| `DocumentTasksPart`（`t:*`） | `WordDocumentBuilder.AddDocumentTask` | `WordReadDocument.Tasks` | `TemplatePackage 原位元組無損透傳` |
| `WebSettingsPart`（`word/webSettings.xml`） | `WordDocumentBuilder.WithWebSettings` | `WordReadDocument.WebSettings` | `TemplatePackage 原位元組無損透傳` |
| `StylesWithEffectsPart`（`stylesWithEffects.xml`） | `WordDocumentBuilder.WithStylesWithEffects` | `WordReadDocument.HasStylesWithEffects` | `TemplatePackage 原位元組無損透傳` |
| `WordprocessingPrinterSettingsPart` | `WordDocumentBuilder.WithSectionPrinterSettings` | `WordReadDocument.PrinterSettingsParts` | `TemplatePackage 原位元組無損透傳` |
| `CoverPageProperties`（`cppr:*`） | `WordDocumentBuilder.WithCoverPageProperties` | `WordReadDocument.CoverPageProperties` | `TemplatePackage 原位元組無損透傳` |
| `w:altChunk`（`AlternativeFormatImportPart`） | `WordDocumentBuilder.AddAltChunk` / `AddAltChunkHtml` / `AddAltChunkRtf` / `AddAltChunkDocx` | `WordReadDocument.AltChunks` | `TemplatePackage 原位元組無損透傳` |
| `b:Sources`（書目資料） | `WordDocumentBuilder.AddBibliographySource` | `WordReadDocument.BibliographySources` | `TemplatePackage 原位元組無損透傳` |
| `MailMerge` / `MailMergeRecipientDataPart` | `WordDocumentBuilder.WithMailMerge` / `AddMailMergeRecipient` | `WordReadDocument.MailMerge` / `MailMergeRecipients` | `TemplatePackage 原位元組無損透傳` |
| `wps:wsp` / `wpg:wgp`（繪圖圖案與群組） | `WordDocumentBuilder.AddDrawingShape` / `AddDrawingShapeGroup` | `WordReadDocument.Shapes` / `TextBoxes` | `TemplatePackage 原位元組無損透傳` |
| `w:documentProtection` / `w:writeProtection` / `w:permStart` | `WordDocumentBuilder.WithDocumentProtection` / `WithWriteProtection` / `BeginEditableRange` / `EndEditableRange` | `WordReadDocument.DocumentSettings` / `EditableRanges` | `TemplatePackage 原位元組無損透傳` |
| `w:smartTag`（智慧標籤） | （僅讀取／既有範本保留，無專屬 Builder 寫入 API） | `WordReadDocument.SmartTags` | `TemplatePackage 原位元組無損透傳` |
| `FootnotesPart` / `EndnotesPart` | `WordDocumentBuilder.AddRichFootnote` / `AddRichEndnote` / `AddEndnote` / `WithFootnoteProperties` / `WithEndnoteProperties` | `WordReadDocument.Footnotes` / `Endnotes` / `FootnoteProperties` / `EndnoteProperties`；`MorionWord.ReadFootnotes` / `ReadEndnotes` | `TemplatePackage 原位元組無損透傳` |
| Track Changes（`w:ins` / `w:del` / 7 `*PrChange` / `MoveFrom` / `MoveTo`） | `MorionWord.RecordTrackedParagraphChange` / `RecordTrackedParagraphChangeAsync` | `MorionWord.ReadRevisions` / `ReadRevisionsAsync`；`WordReadDocument.TrackedChanges` / `FormattingRevisions` | `MorionWord.ApplyRevisionDecisions` / `AcceptAllRevisions` / `RejectAllRevisions`（及 Async 對應） |
| Word 端 SmartArt / `ChartEx` | `WordDocumentBuilder.AddSmartArt` / `AddExtendedChart` | `WordReadDocument.SmartArtDiagrams` / `ExtendedCharts`；`MorionWord.ReadSmartArtDiagrams` / `ReadExtendedCharts` | `WordTemplateEditor.UpdateSmartArtNodeText`；`ChartEx` 為 `TemplatePackage 原位元組無損透傳` |

#### SpreadsheetML（`Morion.Document.Spreadsheet`）

| XML 標籤 / `OpenXmlPart` | Builder / 寫入 API | Reader / 讀取 API | `TemplateEditor` 原地編輯 API |
| :--- | :--- | :--- | :--- |
| `RdRichValue*`（7+1 Part）+ `xl/metadata.xml`（`XLDAPR` / `XLRICHVALUE`）+ `_xlfn.` / `_xlws.` / `_xlpm.` | `WorkbookBuilder.WithRichData`；`MorionSpreadsheet.AddFormulaCompatibilityPrefixes` | `WorkbookReadData.RichData`；`WorksheetReadData.RichValueCells` / `DynamicArrayCells` | `WorkbookTemplateEditor.SetRichValue` / `SetCellFormula` |
| `x14:sparklineGroups` | `WorksheetBuilder.AddSparklineGroup` | `WorksheetReadData.SparklineGroups` | `WorkbookTemplateEditor.AddSparklineGroup` / `RemoveSparklineGroups` |
| `SlicersPart` / `SlicerCachePart` | `WorksheetBuilder.AddSlicer` | `WorksheetReadData.Slicers` | `TemplatePackage 原位元組無損透傳` |
| `TimeLinePart` / `TimeLineCachePart` | `WorksheetBuilder.AddTimeline` | `WorksheetReadData.Timelines` | `TemplatePackage 原位元組無損透傳` |
| `PivotTable` + `PivotChart`（`c:pivotSource`） | `WorksheetBuilder.AddPivotTable` / `AddPivotChart`；`ChartBuilder.WithPivotSource` | `WorkbookReadData.PivotTables` | `TemplatePackage 原位元組無損透傳`（刪除工作表時自動清理孤兒 `pivotCaches`） |
| `ChartsheetPart` | `WorkbookBuilder.AddChartSheet` | `WorkbookReadData.ChartSheets` | `TemplatePackage 原位元組無損透傳` |
| `ExternalWorkbookPart` | `WorkbookBuilder.AddExternalLink` | `WorkbookReadData.ExternalLinks` | `WorkbookTemplateEditor.AddExternalLink` |
| `ConnectionsPart` | `WorkbookBuilder.AddConnection` | `WorkbookReadData.Connections` | `WorkbookTemplateEditor.AddConnection` |
| `QueryTablePart` | `WorksheetBuilder.AddQueryTable` | `WorksheetReadData.QueryTables` | `TemplatePackage 原位元組無損透傳` |
| `CustomXmlMappingsPart`（`xl/xmlMaps.xml`） | `WorkbookBuilder.WithXmlMappings` | `WorkbookReadData.XmlMaps` | `TemplatePackage 原位元組無損透傳` |
| `SingleCellTablePart` | `WorksheetBuilder.AddSingleCellTableEntry` | `WorksheetReadData.SingleCellTables` | `TemplatePackage 原位元組無損透傳` |
| `WorksheetSortMapPart` | `WorksheetBuilder.WithSortMap` | `WorksheetReadData.SortMap` | `TemplatePackage 原位元組無損透傳` |
| `VolatileDependenciesPart` | `WorkbookBuilder.WithVolatileDependencies` | `WorkbookReadData.VolatileDependencies` | `TemplatePackage 原位元組無損透傳` |
| `NamedSheetViewsPart`（`xnsv:*`） | `WorksheetBuilder.AddNamedSheetView` | `WorksheetReadData.NamedSheetViews` | `TemplatePackage 原位元組無損透傳` |
| `SpreadsheetPrinterSettingsPart` | `WorksheetBuilder.WithPrinterSettings` | `WorksheetReadData.PrinterSettingsBytes` | `TemplatePackage 原位元組無損透傳` |
| `EmbeddedObjectPart`（`oleObjects`） | `WorksheetBuilder.AddOleObject` | `WorksheetReadData.OleObjects` | `TemplatePackage 原位元組無損透傳` |
| `scenarios` / `customSheetViews` / `dataConsolidate` / `phoneticPr` | `WorksheetBuilder.AddScenario` / `SetScenariosDisplay` / `AddCustomSheetView` / `WithDataConsolidate` / `WithPhoneticProperties` | `WorksheetReadData.Scenarios` / `CustomSheetViews` / `DataConsolidate` / `PhoneticProperties` | `WorkbookTemplateEditor.AddScenario` / `RemoveScenario`；其餘由 `TemplatePackage 原位元組無損透傳` |
| `cellWatches` / `ignoredErrors` | `WorksheetBuilder.AddCellWatch` / `AddCellWatches` / `AddIgnoredError` | `WorksheetReadData.CellWatches` / `IgnoredErrors` | `WorkbookTemplateEditor.AddIgnoredError` / `RemoveIgnoredErrors`；`cellWatches` 由 `TemplatePackage 原位元組無損透傳` |
| `x14:conditionalFormattings` / `x14:dataValidations` | `WorksheetBuilder.AddExtendedConditionalFormatting` / `AddExtendedDataValidation` | `WorksheetReadData.ConditionalFormats` / `DataValidations` | `WorkbookTemplateEditor.AddConditionalFormatRule` / `SetConditionalFormatRules` / `RemoveConditionalFormatRule` / `ClearConditionalFormatRules` |
| `xdr:sp` / `xdr:cxnSp` / `xdr:grpSp`（繪圖與群組） | `WorksheetBuilder.AddShape` / `AddConnector` / `AddShapeGroup` | `WorksheetReadData.Drawings` | `WorkbookTemplateEditor.AddShape` / `AddConnector` |
| 現代執行緒註解（`WorksheetThreadedCommentsPart`） | `WorksheetBuilder.AddThreadedComment` | `WorksheetReadData.ThreadedComments` | `WorkbookTemplateEditor.AddThreadedComment` / `ResolveThreadedComment` |
| Excel 端 SmartArt / `ChartEx` | `WorksheetBuilder.AddSmartArt` / `AddExtendedChart` | `WorksheetReadData.SmartArtDiagrams` / `ExtendedCharts` | `WorkbookTemplateEditor.AddSmartArt` / `UpdateSmartArtNodeText` / `AddExtendedChart` |

> **串流寫入邊界說明（`StreamingWorkbookWriter`）**：`StreamingWorkbookWriter`（`Create` / `BeginSheet` / `RegisterStyle` / `WriteHeaderRow` / `WriteRow` / `WriteRowValues` / `WriteStyledRow` / `WriteStyledTypedRow` / `WriteTypedRow` / `Finish`）聚焦於超大型工作表低記憶體零 DOM 序列化（支援 `.xltx`、樣式去重、欄寬、凍結窗格、AutoFilter、`<dimension>` 與動態陣列 `cm="1"`）；上述進階分析／繪圖／Rich Data / SmartArt / ChartEx Part 僅由 DOM `WorkbookBuilder` 與 `WorkbookTemplateEditor` 提供。

#### PresentationML（`Morion.Document.Presentation`）

| XML 標籤 / `OpenXmlPart` | Builder / 寫入 API | Reader / 讀取 API | `TemplateEditor` 原地編輯 API |
| :--- | :--- | :--- | :--- |
| 全 16/16 PPT 專屬 Parts 統一讀取入口 | `MorionPresentation.Create` / `PresentationBuilder` | `MorionPresentation.Read` / `PresentationReader.Read` → `PresentationReadDocument` / `PresentationReadSlide` | `MorionPresentation.Edit` / `PresentationTemplateEditor` |
| `HandoutMasterPart` | `PresentationBuilder.WithHandoutMaster` | `PresentationReadDocument.HandoutMaster` / `HandoutMasterPartPath` | `TemplatePackage 原位元組無損透傳` |
| `PresentationPropertiesPart`（`p:showPr`） | `PresentationBuilder.WithShowProperties` | `PresentationReadDocument.ShowProperties` | `TemplatePackage 原位元組無損透傳` |
| `ViewPropertiesPart`（參考線 / `gridSpacing`） | `PresentationBuilder.WithViewProperties` | `PresentationReadDocument.ViewProperties` | `PresentationTemplateEditor.SetViewProperties` |
| `TableStylesPart`（`a:tblStyle`） | 預設與自訂母片管線自動產出 3 組真實 `a:tblStyle` | `PresentationReadDocument.TableStyles` | `TemplatePackage 原位元組無損透傳` |
| `SlideCommentsPart` / `CommentAuthorsPart` + `PowerPointCommentPart` / `PowerPointAuthorsPart`（`p188`） | `PresentationSlideBuilder.AddComment` / `AddModernComment` | `PresentationReadSlide.Comments`（含傳統與現代註解） | `PresentationTemplateEditor.AddComment` / `AddModernComment` |
| `UserDefinedTagsPart`（`p:tagLst`） | `PresentationBuilder.AddTag`；`PresentationSlideBuilder.AddTag` | `PresentationReadDocument.PresentationTags`；`PresentationReadSlide.Tags` | `PresentationTemplateEditor.AddSlideTag` |
| `SlideSyncDataPart`（`p:sldSyncPr`） | `PresentationSlideBuilder.WithSlideSyncData` | `PresentationReadSlide.SlideSyncData` | `PresentationTemplateEditor.SetSlideSyncData` |
| `p:grpSp` / `a:custGeom` / 連接線 | `PresentationSlideBuilder.AddGroup` / `AddShape` / `AddConnector` | `PresentationReadSlide.Groups` / `Shapes` / `Connectors` | `TemplatePackage 原位元組無損透傳` |
| `p14` / `p15` / `p159:morph` 切換 | `PresentationSlideBuilder.WithTransition` | `PresentationReadSlide.Transition` | `TemplatePackage 原位元組無損透傳` |
| `p:timing` / `p:animMotion` 動畫 | `PresentationSlideBuilder.AddAnimation` / `AddAnimationForLastElement` / `AddMotionPathAnimation` | `PresentationReadSlide.Animations` | `TemplatePackage 原位元組無損透傳` |
| `MediaDataPart`（音訊 / 視訊） | `PresentationSlideBuilder.AddAudio` / `AddVideo` | `PresentationReadSlide.MediaItems` | `TemplatePackage 原位元組無損透傳` |
| `p14:sectionLst`（區段） | `PresentationBuilder.AddSection` | `PresentationReadDocument.Sections` | `PresentationTemplateEditor.AddSection` / `RenameSection` / `RemoveSection` |
| `p:custShowLst`（自訂放映） | `PresentationBuilder.AddCustomShow` | `PresentationReadDocument.CustomShows` | `TemplatePackage 原位元組無損透傳`（刪除投影片時自動修剪失效參照） |
| `p:photoAlbum` / `p:kinsoku` / `p:modifyVerifier` | `PresentationBuilder.WithPhotoAlbum` / `WithKinsoku` / `WithWriteProtectionPassword` | `PresentationReadDocument.PhotoAlbum` / `Kinsoku` / `ModifyVerifier` | `TemplatePackage 原位元組無損透傳` |
| `ThemeOverridePart` | `PresentationSlideBuilder.WithThemeOverride` | `PresentationReadSlide.ThemeOverride` | `PresentationTemplateEditor.SetThemeOverride` |
| `FontPart` / `EmbeddedObjectPart`（`p:oleObj`） | `PresentationBuilder.AddEmbeddedFont`；`PresentationSlideBuilder.AddOleObject` | `PresentationReadDocument.EmbeddedFonts`；`PresentationReadSlide.OleObjects` | `TemplatePackage 原位元組無損透傳` |
| PowerPoint 端 SmartArt / `ChartEx` | `PresentationSlideBuilder.AddSmartArt` / `AddExtendedChart` | `PresentationReadSlide.SmartArtDiagrams` / `ExtendedCharts` | `PresentationTemplateEditor.UpdateSmartArtNodeText`；`ChartEx` 為 `TemplatePackage 原位元組無損透傳` |

---

## 3. 安全邊界與刻意排除項目

### 3.1 刻意封鎖項目（維持零巨集與防 XXE 安全原則）

基於「零巨集執行面、零二進位控制項攻擊面」之架構安全設計，以下項目由 `src/Morion.Document/Core/OoxmlFormatCatalog.cs`（`ThrowIfMacroEnabled` / `HasMacroParts`）嚴格拒絕（拋出 `NotSupportedException`），並於三大格式單元測試皆具獨立負面測試長期守護：

- **全部 11 種含巨集與舊版二進位封裝副檔名**：`.docm`、`.dotm`、`.xlsm`、`.xltm`、`.xlam`、`.pptm`、`.potm`、`.ppsm`、`.ppam`、`.sldm`、`.xlsb`。
- **VBA 巨集與舊版工具列 Parts**：`VbaProjectPart`（`vbaProject.bin`）、`VbaDataPart`（`vbaData.xml`）、`WordAttachedToolbarsPart`、`ExcelAttachedToolbarsPart`、`CustomizationPart`。
- **ActiveX 控制項二進位 Parts**：`EmbeddedControlPersistencePart`、`EmbeddedControlPersistenceBinaryDataPart`、`ControlPropertiesPart`。
- **XML / SVG 安全防線**：全引擎所有 XML 與 SVG 解析器強制套用 `DtdProcessing.Prohibit` 與 `XmlResolver = null`，杜絕 XXE 與外部實體存取。

### 3.2 僅剩連線／雲端／加密與極冷門非離線項目

除上述刻意封鎖項目外，對照 Open XML SDK 3.5.1 全集剩餘之未建模 Part 皆屬**需線上身分／雲端服務／加密容器或極冷門非離線項目**；若開啟既有範本檔案含下列任何非巨集 Part，**一律經由 `TemplatePackage` 維持原位元組與原始時間戳無損透傳保留**：

- **XMLDSig 數位簽章**：`DigitalSignatureOriginPart`、`XmlSignaturePart`（未觸碰 XML 採位元組直通保留，不重序列化）。
- **Microsoft Purview Information Protection（MIP）敏感度標籤**：`LabelInfoPart`。
- **Office 雲端增益集（Add-ins）**：`WebExtensionPart`、`WebExTaskpanesPart`。
- **Ribbon / Backstage / QAT UI 自訂**：`RibbonExtensibilityPart`、`RibbonAndBackstageCustomizationsPart`、`QuickAccessToolbarCustomizationsPart`。
- **3D 網格模型**：`Model3DReferenceRelationshipPart`（`am3d:*`）。
- **PowerQuery 遠端查詢與 OLAP / DataModel 快取**：`DataMashup`、外部 OLAP 連線快取。
- **OPC 密碼加密封裝容器**：`EncryptedPackage`（Agile / Standard 檔案層加密）。

---

## 4. 驗收閘門實證紀錄

所有數據均於 Post-Wave-3 凍結原始碼上依序執行 `-c Release` 完整建置、測試、保真度、隔離打包與下游相容性回歸實測取得：

| 驗收閘門 | 實測結果 | 明細與實證數據 |
| :--- | :---: | :--- |
| **`MorionDocument.sln` 建置（`-c Release`）** | **PASS（`0` 警告 / `0` 錯誤）** | 強制啟用 `TreatWarningsAsErrors=true`、`IsAotCompatible=true`、`EnableTrimAnalyzer=true`、`AllowUnsafeBlocks=false`；全部 10 組 Release DLL 合計 `7,710,208 B`（`7.35 MB` / `7,529.5 KB`），純 PDF（`Core` + `Pdf`）= `1,899.5 KB`（~`1.86 MB`），`Markdown.Core` = `565.0 KB`（零相依）。 |
| **`Morion Document` MSTest（`9` 套件）** | **`1,660 / 1,660` PASS** | `Morion.Document.Tests` **`1,399 / 1,399`**（含 Wave 1–3 共 `299` 個嚴格單一 AAA OOXML 對齊測試）+ `Graphics.Tests` **`61 / 61`** + `Markdown.Tests` **`66 / 66`** + `Markdown.Core.Tests` **`106 / 106`** + 5 組獨立隔離套件（`Pdf` `7` + `Spreadsheet` `5` + `Wordprocessing` `6` + `Presentation` `5` + `Graphics` `5`）；`0` 失敗、`0` 跳過。 |
| **下游 `Morion Office` 回歸測試（`4` 套件）** | **`756 / 756` PASS** | `Morion.DocumentEditor.Tests` **`374 / 374`** + `Morion.DocumentEditor.Rendering.Tests` **`173 / 173`** + `Morion.DocumentEditor.AeroUi.Tests` **`61 / 61`** + `Morion.Office.Shell.AeroUi.Tests` **`148 / 148`**；`0` 警告、`0` 錯誤、`0` 公開型別碰撞（覆蓋原單體時期全 `862` 個公開型別）。 |
| **跨儲存庫單元測試總計** | **`2,416 / 2,416` PASS** | `Morion Document` (`1,660`) + `Morion Office` (`756`) 全數通過，零回歸。 |
| **基準輸出對等驗證（`--verify`）** | **`86 / 86` PASS** | 全部 6 組 BenchmarkDotNet 套件輸出對等全數通過；基準測試程式碼零更動。 |
| **保真度與公開標準閘門（`--fidelity`）** | **`24 / 24` PASS** | `18 / 18` 視覺／結構保真度閘門 + `6 / 6` 公開標準一致性套件（含 `12 / 12` 組 `OpenXmlValidator` `0` Schema 錯誤）。 |
| **`OpenXmlValidator` 嚴格 Schema 驗證** | **`0` Schema 錯誤** | 全線 Word / Excel / PowerPoint / Chart / SmartArt 測試套件皆針對 `Office2021` 與 `Microsoft365` 雙版本驗證，**`0` 筆錯誤、零抑制／零過濾**。 |
| **隔離 `Pack-And-Test.ps1` + NativeAOT / Trim 閘門** | **PASS（`0` 警告）** | `-c Release` 依拓樸順序打包全 10 組 `.nupkg` + `.snupkg`（`0` `IL2xxx` / `IL3xxx` / `CS1591` / `CA*` 警告），**5/5** 獨立套件 `PublishAot=true` 冒煙測試全數通過（`Pdf`、`Spreadsheet`、`Word`、`Presentation`、`Markdown.Core`）。 |
| **API 文件元資料（`docs/api-data.js`）** | **PASS（`node --check` `0`）** | `10` 套件、`34` 命名空間、`988` 公開型別、`9,439` 公開成員（總計 `7,710,208 B` / `7.35 MB`：`Core` `98` / `350.5 KB`、`OoxmlCommon` `53` / `462.5 KB`、`Wordprocessing` `158` / `862.5 KB`、`Presentation` `157` / `1,190.5 KB`、`Spreadsheet` `255` / `1,879.5 KB`、`Pdf` `144` / `1,549.0 KB`、`Morion.Document` `9` / `272.0 KB`、`Graphics` `10` / `63.5 KB`、`Markdown.Core` `86` / `565.0 KB`、`Markdown` `18` / `334.5 KB`）。 |
| **靜態衛生與零假實作稽核** | **`0` 缺陷 / `0` 假實作** | 全 `544` 個 `src/` `.cs` 檔與全部新測試檔：`0` `Phase+數字` 命名、`0` `NotImplementedException` / `TODO` / `FIXME` / `HACK` / `STUB`、`0` `unsafe`、`0` `Reflection.Emit` / `Expression.Compile`、`0` `lock(object)`、`0` 寬泛 `catch`。 |
