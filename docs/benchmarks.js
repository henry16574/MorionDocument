(() => {
  "use strict";

  const DATA = window.MORION_BENCHMARK_DATA || null;

  const I18N = {
    en: {
      pageTitle: "Benchmarks, Fidelity & Conformance — Morion Document v1.1.0",
      "nav.overview": "Overview",
      "nav.tutorials": "Tutorials",
      "nav.benchmarks": "Benchmarks",
      "nav.apiDocs": "API Docs",
      "nav.searchPlaceholder": "Search PDF, DOCX, 525-fn, Raster, Markdown...",
      "hero.eyebrow": "REPRODUCIBLE BENCHMARKS · SPEED · MEMORY/GC · FIDELITY · CONFORMANCE",
      "hero.title": "Speed Benchmarks, Visual Fidelity & Standards Conformance",
      "hero.subtitle": "Measured directly via BenchmarkDotNet ([MemoryDiagnoser] + [ThreadingDiagnoser], P50/P95) against DocumentFormat.OpenXml, QuestPDF, UglyToad.PdfPig, SkiaSharp CPU, and Markdig.",
      "kpi.speed": "Speed Benchmarks",
      "kpi.fidelity": "Fidelity Gates Passed",
      "kpi.conformance": "Public Standards Passed",
      "kpi.repro": "Reproducible CLI",
      "pillars.speed": "1. Speed & Memory Benchmarks",
      "pillars.fidelity": "2. Fidelity Verification",
      "pillars.conformance": "3. Public Standards",
      "pillars.repro": "4. Reproducible CLI",
      "speed.title": "Speed & Memory Efficiency Benchmarks",
      "speed.subtitle": "Pure .NET 10 Morion Document, Graphics & Markdown vs Open XML SDK, QuestPDF, PdfPig, SkiaSharp CPU & Markdig (Ratio < 1.00 = faster than external baseline).",
      "speed.modeAll": "All",
      "speed.modeCompared": "vs Baselines",
      "speed.modeScalability": "Scalability",
      "speed.modeStandalone": "Standalone",
      "speed.searchPlaceholder": "Filter scenario or method...",
      "speed.noResults": "No matching speed benchmarks for the current filter.",
      "speed.pending": "Run BenchmarkDotNet (-c Release) and docs/generate-benchmarks-data.ps1 to populate measurements.",
      "speed.allGroups": "All",
      "speed.baseline": "Baseline",
      "speed.faster": "faster",
      "speed.slower": "slower",
      "speed.noSigDiff": "No sig. diff",
      "speed.scaleBadge": "Scale",
      "speed.batchTitle": "Multi-Core Concurrency & Batch Throughput (1T vs All Cores)",
      "speed.batchSub": "End-to-end single-thread (Seq 1T) vs parallel all-core (Par All) batch scaling across PDF, Word, Excel Streaming, 525-Formula Engine, 150 DPI PDF Rasterization, and Markdown from artifacts/benchmarks/results/BatchDocumentThroughput-report.md (--batch-throughput).",
      "speed.bColWorkload": "Workload",
      "speed.bColScenario": "Scenario",
      "speed.bColTotal": "Total (ms)",
      "speed.bColMsOp": "ms/op",
      "speed.bColTp": "Throughput (ops/s)",
      "speed.bColSpeedup": "Speedup",
      "speed.bColCores": "Active Cores",
      "speed.bColAlloc": "Alloc (MB)",
      "speed.bColGc": "GC (0/1/2)",
      "fidelity.title": "Output Parity & Visual Fidelity Verification",
      "fidelity.subtitle": "1:1 visual & structural parity gates measured with PSNR, SSIM, character/cell/row exactness, lossless linearization, and round-trip audits against SkiaSharp, QuestPDF, PdfPig, and Open XML SDK.",
      "fidelity.searchPlaceholder": "Filter fidelity cases...",
      "fidelity.colCase": "Case",
      "fidelity.colTarget": "Target",
      "fidelity.colStatus": "Status",
      "fidelity.colKeyMetrics": "Key Metrics",
      "fidelity.colDetails": "Measured Details",
      "fidelity.noResults": "No matching fidelity cases found.",
      "fidelity.pending": "Run --fidelity to generate artifacts/benchmarks/fidelity-report.json.",
      "conformance.title": "Public Standards & Schema Conformance",
      "conformance.subtitle": "Verified against official schema validators and public specifications (Microsoft 365 OpenXmlValidator, Excel 365 525-Function Vectors, ISO 32000-1/2 + PAdES B-B, ISO 19005 PDF/A & ISO 14289-1 PDF/UA-1, ECMA-376 OMML, CommonMark 0.31.2 + GFM).",
      "conformance.noResults": "No conformance suites available yet. Run --fidelity to generate artifacts/benchmarks/fidelity-report.json.",
      "conformance.reference": "Reference",
      "conformance.vectors": "vectors",
      "repro.title": "Reproduce Locally",
      "repro.subtitle": "Run functional parity verification, fidelity & conformance gates, multi-core throughput stress tests, full BenchmarkDotNet suites, and regenerate all reports from real outputs.",
      "common.copy": "Copy",
      "common.copied": "Copied!",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.benchMdEn": "BENCHMARKS.md (EN)",
      "footer.benchMdZh": "BENCHMARKS.zh-TW.md",
      "footer.readmeEn": "README (English)",
      "footer.readmeZh": "README (繁體中文)",
      "footer.license": "MITNC-1.0 License"
    },
    "zh-TW": {
      pageTitle: "效能基準、保真度與公開標準 — Morion Document v1.1.0",
      "nav.overview": "總覽首頁",
      "nav.tutorials": "教學與遷移",
      "nav.benchmarks": "效能基準",
      "nav.apiDocs": "API 文件",
      "nav.searchPlaceholder": "搜尋 PDF、DOCX、525 公式、光柵化、Markdown...",
      "hero.eyebrow": "可重現效能基準 · 速度 · 記憶體與 GC · 保真度 · 公開標準",
      "hero.title": "速度基準、視覺保真度與公開標準一致性",
      "hero.subtitle": "以 BenchmarkDotNet（[MemoryDiagnoser] + [ThreadingDiagnoser]、P50/P95）實測對比 DocumentFormat.OpenXml、QuestPDF、UglyToad.PdfPig、SkiaSharp CPU 與 Markdig。",
      "kpi.speed": "速度基準項目",
      "kpi.fidelity": "保真度硬閘門通過",
      "kpi.conformance": "公開標準套件通過",
      "kpi.repro": "一鍵重現指令",
      "pillars.speed": "1. 速度與記憶體基準",
      "pillars.fidelity": "2. 保真度驗證",
      "pillars.conformance": "3. 公開標準一致性",
      "pillars.repro": "4. 重現驗證指令",
      "speed.title": "速度與記憶體效率基準（Speed & Memory Benchmarks）",
      "speed.subtitle": "純 .NET 10 Morion Document / Graphics / Markdown 對比 Open XML SDK、QuestPDF、PdfPig、SkiaSharp CPU 與 Markdig（Ratio < 1.00 表示快於外部基準）。",
      "speed.modeAll": "全部",
      "speed.modeCompared": "對比外部基準",
      "speed.modeScalability": "規模擴展",
      "speed.modeStandalone": "獨立能力",
      "speed.searchPlaceholder": "篩選測試場景或方法...",
      "speed.noResults": "找不到符合目前篩選條件的速度基準測試。",
      "speed.pending": "請執行 BenchmarkDotNet (-c Release) 與 docs/generate-benchmarks-data.ps1 載入實測數據。",
      "speed.allGroups": "全部",
      "speed.baseline": "基準",
      "speed.faster": "較快",
      "speed.slower": "較慢",
      "speed.noSigDiff": "無顯著差異",
      "speed.scaleBadge": "規模矩陣",
      "speed.batchTitle": "多核心併發與批次吞吐量實測（單執行緒 vs 全核心平行）",
      "speed.batchSub": "來源為 artifacts/benchmarks/results/BatchDocumentThroughput-report.md（--batch-throughput），涵蓋 PDF、Word、Excel 串流、525 公式引擎、150 DPI PDF 光柵化與 Markdown。",
      "speed.bColWorkload": "工作負載",
      "speed.bColScenario": "測試場景",
      "speed.bColTotal": "總耗時 (ms)",
      "speed.bColMsOp": "ms/次",
      "speed.bColTp": "吞吐量 (ops/s)",
      "speed.bColSpeedup": "加速比",
      "speed.bColCores": "活躍核心",
      "speed.bColAlloc": "配置量 (MB)",
      "speed.bColGc": "GC (0/1/2)",
      "fidelity.title": "輸出等價性與視覺保真度驗證",
      "fidelity.subtitle": "以 PSNR、SSIM、字元／儲存格／列數精確對齊、無損線性化與雙向往返稽核，對比 SkiaSharp、QuestPDF、PdfPig 與 Open XML SDK 之 1:1 硬閘門。",
      "fidelity.searchPlaceholder": "篩選保真度案例...",
      "fidelity.colCase": "驗證項目",
      "fidelity.colTarget": "目標規格",
      "fidelity.colStatus": "狀態",
      "fidelity.colKeyMetrics": "核心指標",
      "fidelity.colDetails": "實測數據明細",
      "fidelity.noResults": "找不到符合目前篩選條件的保真度驗證案例。",
      "fidelity.pending": "請執行 --fidelity 以產生 artifacts/benchmarks/fidelity-report.json。",
      "conformance.title": "公開標準與結構描述一致性（Public Standards）",
      "conformance.subtitle": "以官方驗證器與公開規格驗證（Microsoft 365 OpenXmlValidator、Excel 365 525 函式向量、ISO 32000-1/2 + PAdES B-B、ISO 19005 PDF/A 與 ISO 14289-1 PDF/UA-1、ECMA-376 OMML、CommonMark 0.31.2 + GFM）。",
      "conformance.noResults": "尚無公開標準報告，請執行 --fidelity 產生 artifacts/benchmarks/fidelity-report.json。",
      "conformance.reference": "參考驗證基準",
      "conformance.vectors": "組向量",
      "repro.title": "本地重現指令",
      "repro.subtitle": "執行輸出等價性驗證、保真度硬閘門、多核心吞吐量測試、BenchmarkDotNet 完整基準，並由實測輸出重新產生所有報告。",
      "common.copy": "複製",
      "common.copied": "已複製！",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.benchMdEn": "BENCHMARKS.md（英文）",
      "footer.benchMdZh": "BENCHMARKS.zh-TW.md（繁體中文）",
      "footer.readmeEn": "README（英文版）",
      "footer.readmeZh": "README（繁體中文）",
      "footer.license": "MITNC-1.0 授權"
    }
  };

  const FIDELITY_CATS = [
    { id: "all", en: "All", zh: "全部" },
    { id: "graphics", en: "Graphics Raster & Diff", zh: "光柵化與像素比對" },
    { id: "pdf", en: "PDF 1.7 / 2.0", zh: "PDF 排版與解析" },
    { id: "ooxml", en: "OOXML (Word/Excel/PPTX)", zh: "OOXML 文件套件" },
    { id: "formulas", en: "525-Formula Engine", zh: "525 公式引擎" },
    { id: "math", en: "Math & OMML", zh: "數學公式與 OMML" },
    { id: "markdown", en: "Markdown Bridge", zh: "Markdown 橋接" }
  ];

  const REPRO_COMMANDS = [
    {
      labelEn: "1. Build Benchmarks (Release, no Debugger)",
      labelZh: "1. 建置基準測試專案（Release 最佳化模式）",
      cmd: "dotnet build .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --nologo"
    },
    {
      labelEn: "2. Run Output Parity & Validation Check (--verify across all 86 methods)",
      labelZh: "2. 執行全基準輸出等價性與結構驗證（--verify，涵蓋全部 86 個基準方法）",
      cmd: "dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --no-build -- --verify"
    },
    {
      labelEn: "3. Run Visual Fidelity & Public Standards Conformance Gates (--fidelity)",
      labelZh: "3. 執行視覺保真度硬閘門與公開標準一致性驗證（--fidelity）",
      cmd: "dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --no-build -- --fidelity"
    },
    {
      labelEn: "4. Run Multi-Core Concurrency & Batch Throughput Stress Matrix (--batch-throughput)",
      labelZh: "4. 執行單執行緒對比全核心平行批次吞吐量基準（--batch-throughput）",
      cmd: "dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --no-build -- --batch-throughput"
    },
    {
      labelEn: "5. Run Full BenchmarkDotNet Speed, Memory & Threading Suites (--filter *)",
      labelZh: "5. 執行完整 BenchmarkDotNet 速度、記憶體與執行緒競爭基準測試（--filter *）",
      cmd: "dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --no-build -- --filter *"
    },
    {
      labelEn: "6. Regenerate docs/benchmarks-data.js, 3-panel SVG charts, BENCHMARKS.md & BENCHMARKS.zh-TW.md",
      labelZh: "6. 由實測報表自動重新產生 docs/benchmarks-data.js、SVG 加速圖與中英雙語 BENCHMARKS.md",
      cmd: "powershell -ExecutionPolicy Bypass -File .\\docs\\generate-benchmarks-data.ps1"
    }
  ];

  let lang = resolveInitialLang();
  let activeSpeedGroup = "all";
  let activeSpeedMode = "all";
  let speedQuery = "";
  let activeFidelityCat = "all";
  let fidelityQuery = "";

  function resolveInitialLang() {
    const params = new URLSearchParams(window.location.search);
    const q = params.get("lang");
    if (q === "zh-TW" || q === "en") return q;
    const saved = safeGetStorage("morion.lang");
    if (saved === "zh-TW" || saved === "en") return saved;
    return "en";
  }

  function safeGetStorage(key) {
    try { return window.localStorage.getItem(key); } catch { return null; }
  }

  function safeSetStorage(key, val) {
    try { window.localStorage.setItem(key, val); } catch { /* ignore */ }
  }

  function applyTheme(theme) {
    document.documentElement.setAttribute("data-theme", theme);
    const ico = document.getElementById("themeIcon");
    if (ico) ico.textContent = theme === "dark" ? "☀" : "☾";
    safeSetStorage("morion.theme", theme);
  }

  function t(key) {
    return (I18N[lang] && I18N[lang][key]) || I18N.en[key] || key;
  }

  function escapeHtml(str) {
    return String(str == null ? "" : str)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function updateCrossLinks() {
    const q = `?lang=${lang}`;
    const map = {
      brandHomeLink: `index.html${q}`,
      navOverview: `index.html${q}`,
      navTutorials: `tutorials.html${q}`,
      navBenchmarks: `benchmarks.html${q}`,
      navApi: `api.html${q}`,
      footerOverview: `index.html${q}`,
      footerTutorials: `tutorials.html${q}`,
      footerApi: `api.html${q}`
    };
    Object.entries(map).forEach(([id, href]) => {
      const el = document.getElementById(id);
      if (el) el.setAttribute("href", href);
    });
  }

  function applyTranslations() {
    document.documentElement.lang = lang === "zh-TW" ? "zh-Hant" : "en";
    document.title = t("pageTitle");

    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const key = el.getAttribute("data-i18n");
      if (key) el.textContent = t(key);
    });

    document.querySelectorAll("[data-i18n-placeholder]").forEach((el) => {
      const key = el.getAttribute("data-i18n-placeholder");
      if (key) el.setAttribute("placeholder", t(key));
    });

    const langLabel = document.getElementById("langLabel");
    if (langLabel) langLabel.textContent = lang === "zh-TW" ? "English" : "繁體中文";

    updateCrossLinks();
  }

  function renderHeroMetaAndKpis() {
    if (!DATA) return;
    const envStrip = document.getElementById("envStrip");
    const chips = [];
    const env = DATA.environment || {};
    const fEnv = (DATA.fidelity && DATA.fidelity.environment) || {};

    if (env.cpu) chips.push(env.cpu.split(",")[0]);
    if (env.os) chips.push(env.os);
    else if (fEnv.os) chips.push(fEnv.os);
    if (env.runtime) chips.push(env.runtime.split("(")[0].trim());
    else if (fEnv.runtime) chips.push(fEnv.runtime);
    if (env.bdnVersion) chips.push(env.bdnVersion);
    if (fEnv.openXmlVersion) chips.push(`OpenXml ${fEnv.openXmlVersion}`);
    if (fEnv.questPdfVersion) chips.push(`QuestPDF ${fEnv.questPdfVersion}`);
    if (fEnv.skiaSharpVersion) chips.push(`SkiaSharp ${fEnv.skiaSharpVersion}`);
    if (fEnv.markdigVersion) chips.push(`Markdig ${fEnv.markdigVersion}`);
    if (env.jobConfig) chips.push(env.jobConfig);

    envStrip.innerHTML = chips.map((c, idx) =>
      `<span class="meta-chip${idx === 0 ? " accent" : ""}">${escapeHtml(c)}</span>`
    ).join("");

    // KPI 1: Speed
    const sp = DATA.speed || {};
    document.getElementById("kpiSpeedVal").textContent = `${sp.totalMeasurements || 0}`;
    document.getElementById("kpiSpeedLbl").textContent = lang === "zh-TW"
      ? `${sp.totalScenarios || 0} 場景 · ${sp.totalSuites || 0} 套件實測`
      : `${sp.totalScenarios || 0} Scenarios · ${sp.totalSuites || 0} Suites`;

    // KPI 2: Fidelity
    const fid = DATA.fidelity || {};
    const fSum = fid.summary || {};
    if (fid.available && fSum.total > 0) {
      document.getElementById("kpiFidelityVal").textContent = `${fSum.passed} / ${fSum.total} PASS`;
      document.getElementById("kpiFidelityLbl").textContent = lang === "zh-TW"
        ? `保真度硬閘門（${fSum.failed || 0} 失敗）`
        : `Fidelity Gates (${fSum.failed || 0} Fail)`;
    } else {
      document.getElementById("kpiFidelityVal").textContent = "Pending";
    }

    // KPI 3: Conformance
    const conf = DATA.conformance || {};
    if (conf.available && conf.suitesTotal > 0) {
      document.getElementById("kpiConformanceVal").textContent = `${conf.suitesPassed} / ${conf.suitesTotal} PASS`;
      document.getElementById("kpiConformanceLbl").textContent = lang === "zh-TW"
        ? `公開標準（${conf.vectorsPassed}/${conf.vectorsTotal} 向量）`
        : `Public Standards (${conf.vectorsPassed}/${conf.vectorsTotal} vectors)`;
    } else {
      document.getElementById("kpiConformanceVal").textContent = "Pending";
    }
  }

  function getGroupLabel(groupId) {
    const groups = (DATA && DATA.speed && DATA.speed.groups) || [];
    const found = groups.find((g) => g.id === groupId);
    if (!found) return groupId;
    return lang === "zh-TW" ? found.zh : found.en;
  }

  function renderSpeedCategoryPills() {
    const host = document.getElementById("speedCategoryPills");
    const scenarios = (DATA && DATA.speed && DATA.speed.scenarios) || [];
    const groups = (DATA && DATA.speed && DATA.speed.groups) || [];

    const counts = { all: scenarios.length };
    scenarios.forEach((sc) => {
      counts[sc.group] = (counts[sc.group] || 0) + 1;
    });

    const items = [{ id: "all", label: t("speed.allGroups"), count: counts.all }];
    groups.forEach((g) => {
      if (counts[g.id] > 0) {
        items.push({ id: g.id, label: lang === "zh-TW" ? g.zh : g.en, count: counts[g.id] });
      }
    });

    host.innerHTML = items.map((item) => {
      const act = item.id === activeSpeedGroup ? "active" : "";
      return `<button type="button" class="filter-pill ${act}" data-group="${escapeHtml(item.id)}">${escapeHtml(item.label)} (${item.count})</button>`;
    }).join("");

    host.querySelectorAll(".filter-pill").forEach((btn) => {
      btn.addEventListener("click", () => {
        activeSpeedGroup = btn.getAttribute("data-group") || "all";
        renderSpeedCategoryPills();
        renderSpeedBenchmarks();
      });
    });
  }

  function resolveEngineCss(engineId) {
    switch (engineId) {
      case "morion-core": return { pill: "engine-morion-core", bar: "bar-morion-core" };
      case "morion-gfx":  return { pill: "engine-morion-gfx",  bar: "bar-morion-gfx" };
      case "morion-md":   return { pill: "engine-morion-md",   bar: "bar-morion-md" };
      case "questpdf":    return { pill: "engine-questpdf",    bar: "bar-questpdf" };
      case "pdfpig":      return { pill: "engine-pdfpig",      bar: "bar-pdfpig" };
      case "skia":        return { pill: "engine-skia",        bar: "bar-skia" };
      case "markdig":     return { pill: "engine-markdig",     bar: "bar-markdig" };
      case "openxml":
      default:            return { pill: "engine-openxml",     bar: "bar-openxml" };
    }
  }

  function formatRatioBadge(row) {
    if (row.isBaseline) {
      return `<span class="ratio-badge ratio-baseline">1.00× ${escapeHtml(t("speed.baseline"))}</span>`;
    }
    if (typeof row.ratio !== "number" || !Number.isFinite(row.ratio)) {
      return `<span class="ratio-badge ratio-baseline">—</span>`;
    }
    const rText = `${row.ratio.toFixed(2)}×`;
    if (row.isStatisticallySignificant === false) {
      return `<span class="ratio-badge ratio-parity" title="Difference falls within BenchmarkDotNet Error bounds">${rText} · ${escapeHtml(t("speed.noSigDiff"))}</span>`;
    }
    if (row.ratio < 0.98 && typeof row.speedup === "number" && Number.isFinite(row.speedup)) {
      const spText = row.speedup >= 10 ? `${row.speedup.toFixed(1)}×` : `${row.speedup.toFixed(2)}×`;
      return `<span class="ratio-badge ratio-fast">${rText} · ${spText} ${escapeHtml(t("speed.faster"))}</span>`;
    }
    if (row.ratio <= 1.02) {
      return `<span class="ratio-badge ratio-parity">${rText} · ${escapeHtml(t("speed.noSigDiff"))}</span>`;
    }
    return `<span class="ratio-badge ratio-slow">${rText} ${escapeHtml(t("speed.slower"))}</span>`;
  }

  function formatRowSubmeta(row) {
    const parts = [];
    if (row.medianDisplay && row.medianDisplay !== "-") {
      parts.push(`P50 ${row.medianDisplay}`);
    }
    if (row.p95Display && row.p95Display !== "-") {
      parts.push(`P95 ${row.p95Display}`);
    }
    if (row.stdDevDisplay && row.stdDevDisplay !== "-") {
      parts.push(`SD ${row.stdDevDisplay}`);
    }
    const g0 = typeof row.gen0 === "number" ? row.gen0 : 0;
    const g1 = typeof row.gen1 === "number" ? row.gen1 : 0;
    const g2 = typeof row.gen2 === "number" ? row.gen2 : 0;
    if (g0 > 0 || g1 > 0 || g2 > 0) {
      parts.push(`GC ${g0.toFixed(1)}/${g1.toFixed(1)}/${g2.toFixed(1)}`);
    } else if (row.allocatedBytes === 0) {
      parts.push("GC 0/0/0");
    }
    if (typeof row.lockContentions === "number" && row.lockContentions > 0) {
      parts.push(`Locks ${row.lockContentions.toFixed(4)}`);
    }
    return parts.join(" · ");
  }

  function renderSpeedBenchmarks() {
    const container = document.getElementById("speedGroupsContainer");
    const emptyEl = document.getElementById("speedEmpty");
    const countEl = document.getElementById("speedCount");
    const scenarios = (DATA && DATA.speed && DATA.speed.scenarios) || [];
    const q = speedQuery.trim().toLowerCase();

    if (scenarios.length === 0) {
      container.innerHTML = "";
      countEl.textContent = "0";
      emptyEl.textContent = t("speed.pending");
      emptyEl.classList.remove("hidden");
      renderBatchThroughputTable();
      return;
    }

    const filtered = scenarios.filter((sc) => {
      if (activeSpeedGroup !== "all" && sc.group !== activeSpeedGroup) return false;
      if (activeSpeedMode === "compared" && !sc.hasBaseline) return false;
      if (activeSpeedMode === "scalability" && !sc.isScalability) return false;
      if (activeSpeedMode === "standalone" && sc.hasBaseline) return false;
      if (!q) return true;
      const hay = [
        sc.scenario,
        sc.suite,
        sc.group,
        sc.scaleTier || "",
        getGroupLabel(sc.group),
        ...(sc.rows || []).map((r) => `${r.method} ${r.engineLabel}`)
      ].join(" ").toLowerCase();
      return hay.includes(q);
    });

    const totalRowsShown = filtered.reduce((acc, sc) => acc + (sc.rows ? sc.rows.length : 0), 0);
    countEl.textContent = `${filtered.length} / ${scenarios.length} (${totalRowsShown})`;

    if (filtered.length === 0) {
      container.innerHTML = "";
      emptyEl.textContent = t("speed.noResults");
      emptyEl.classList.remove("hidden");
    } else {
      emptyEl.classList.add("hidden");
      container.innerHTML = filtered.map((sc) => {
        const rows = sc.rows || [];
        const validMeans = rows.map((r) => r.meanUs).filter((v) => typeof v === "number" && Number.isFinite(v) && v > 0);
        const maxMean = validMeans.length ? Math.max(...validMeans) : 1;
        const minMean = validMeans.length ? Math.min(...validMeans) : null;

        const rowsHtml = rows.map((r) => {
          const pct = (typeof r.meanUs === "number" && Number.isFinite(r.meanUs) && maxMean > 0)
            ? Math.max(2, Math.min(100, (r.meanUs / maxMean) * 100))
            : 0;
          const isWinner = sc.hasBaseline && minMean !== null && r.meanUs === minMean && r.ratio < 1.0 && r.isStatisticallySignificant !== false;
          const css = resolveEngineCss(r.engine);
          const errHtml = r.errorDisplay && r.errorDisplay !== "-" ? `<span class="mean-err">± ${escapeHtml(r.errorDisplay)}</span>` : "";
          const subMeta = formatRowSubmeta(r);
          const subMetaHtml = subMeta ? `<div class="method-submeta" title="${escapeHtml(subMeta)}">${escapeHtml(subMeta)}</div>` : "";
          const allocSubHtml = (!r.isBaseline && typeof r.allocRatio === "number" && Number.isFinite(r.allocRatio))
            ? `<span class="alloc-sub">${r.allocRatio.toFixed(2)}× alloc</span>`
            : (r.isBaseline && sc.hasBaseline ? `<span class="alloc-sub">1.00× base</span>` : "");

          return `
            <div class="bench-row${isWinner ? " is-winner" : ""}">
              <div class="row-method-cell">
                <div class="row-method-top">
                  <span class="engine-pill ${css.pill}">${escapeHtml(r.engineLabel)}</span>
                  <span class="method-name" title="${escapeHtml(r.method)}">${escapeHtml(r.method)}</span>
                </div>
                ${subMetaHtml}
              </div>
              <div class="bar-track" aria-hidden="true">
                <div class="bar-fill ${css.bar}" style="width:${pct.toFixed(1)}%"></div>
              </div>
              <div class="mean-cell" title="${escapeHtml(r.meanRaw || r.meanDisplay)}">
                ${escapeHtml(r.meanDisplay || "-")}
                ${errHtml}
              </div>
              <div class="ratio-cell">
                ${formatRatioBadge(r)}
              </div>
              <div class="alloc-cell" title="Managed Allocated per Op">
                ${escapeHtml(r.allocatedDisplay || "-")}
                ${allocSubHtml}
              </div>
            </div>`;
        }).join("");

        const scaleHtml = sc.isScalability && sc.scaleTier
          ? `<span class="scale-tag">${escapeHtml(sc.scaleTier)}</span>`
          : "";

        return `
          <article class="glass-card scenario-card">
            <div class="scenario-header">
              <div class="scenario-title-wrap">
                <span class="cat-badge">${escapeHtml(getGroupLabel(sc.group))}</span>
                <h3 class="scenario-name">${escapeHtml(sc.scenario)}</h3>
                ${scaleHtml}
              </div>
              <span class="suite-tag">${escapeHtml(sc.suite)}</span>
            </div>
            <div class="scenario-rows">
              ${rowsHtml}
            </div>
          </article>`;
      }).join("");
    }

    renderBatchThroughputTable();
  }

  function renderBatchThroughputTable() {
    const block = document.getElementById("batchThroughputBlock");
    if (!block) return;
    const batch = DATA && DATA.speed && DATA.speed.batchThroughput;
    if (!batch || !batch.rows || batch.rows.length === 0) {
      block.classList.add("hidden");
      return;
    }

    const q = speedQuery.trim().toLowerCase();
    const showForMode = activeSpeedMode !== "standalone";
    const rows = batch.rows.filter((r) => {
      if (!q) return true;
      return `${r.workload} ${r.scenario} batch parallel concurrency 1t`.toLowerCase().includes(q);
    });

    if (!showForMode || rows.length === 0) {
      block.classList.add("hidden");
      return;
    }

    block.classList.remove("hidden");
    const envEl = document.getElementById("batchThroughputEnv");
    if (envEl) envEl.textContent = batch.environment || "Multi-Core Batch Throughput";
    document.getElementById("batchThroughputBody").innerHTML = rows.map((r) => {
      const total = typeof r.totalMs === "number" ? `${r.totalMs.toFixed(1)}` : "-";
      const msOp = typeof r.msPerOp === "number" ? `${r.msPerOp.toFixed(4)}` : "-";
      const tp = typeof r.throughput === "number" ? `${r.throughput.toLocaleString("en-US", { minimumFractionDigits: 1, maximumFractionDigits: 1 })}` : "-";
      const cores = typeof r.activeCores === "number" ? `${r.activeCores.toFixed(2)}` : "-";
      const alloc = typeof r.allocMb === "number" ? `${r.allocMb.toFixed(1)}` : "-";
      const isBaseline = r.speedup === "1.00×" || r.speedup === "1.00x";
      const spVal = parseFloat(String(r.speedup || "").replace(/[^0-9.]/g, ""));
      const spClass = isBaseline ? "ratio-baseline" : (spVal > 1.05 ? "ratio-fast" : (spVal >= 0.95 ? "ratio-parity" : "ratio-slow"));
      return `
        <tr>
          <td>${escapeHtml(r.workload)}</td>
          <td><code>${escapeHtml(r.scenario)}</code></td>
          <td class="num-col"><strong>${escapeHtml(total)}</strong></td>
          <td class="num-col">${escapeHtml(msOp)}</td>
          <td class="num-col">${escapeHtml(tp)}</td>
          <td class="num-col"><span class="ratio-badge ${spClass}">${escapeHtml(r.speedup || "-")}</span></td>
          <td class="num-col">${escapeHtml(cores)}</td>
          <td class="num-col">${escapeHtml(alloc)}</td>
          <td class="num-col"><code>${escapeHtml(r.gc || "-")}</code></td>
        </tr>`;
    }).join("");
  }

  function renderFidelityCategoryPills() {
    const host = document.getElementById("fidelityCategoryPills");
    const cases = (DATA && DATA.fidelity && DATA.fidelity.cases) || [];

    const counts = { all: cases.length };
    cases.forEach((c) => {
      counts[c.category] = (counts[c.category] || 0) + 1;
    });

    const knownIds = new Set(FIDELITY_CATS.map((c) => c.id));
    const visibleCats = FIDELITY_CATS.filter((c) => c.id === "all" || counts[c.id] > 0);
    Object.keys(counts).forEach((k) => {
      if (k !== "all" && !knownIds.has(k) && counts[k] > 0) {
        const label = k.charAt(0).toUpperCase() + k.slice(1);
        visibleCats.push({ id: k, en: label, zh: label });
      }
    });

    host.innerHTML = visibleCats.map((c) => {
      const label = lang === "zh-TW" ? c.zh : c.en;
      const act = c.id === activeFidelityCat ? "active" : "";
      return `<button type="button" class="filter-pill ${act}" data-fcat="${escapeHtml(c.id)}">${escapeHtml(label)} (${counts[c.id] || 0})</button>`;
    }).join("");

    host.querySelectorAll(".filter-pill").forEach((btn) => {
      btn.addEventListener("click", () => {
        activeFidelityCat = btn.getAttribute("data-fcat") || "all";
        renderFidelityCategoryPills();
        renderFidelityTable();
      });
    });
  }

  function getFidelityCatLabel(catId) {
    const found = FIDELITY_CATS.find((c) => c.id === catId);
    if (!found) return catId;
    return lang === "zh-TW" ? found.zh : found.en;
  }

  function renderFidelityTable() {
    const tbody = document.getElementById("fidelityBody");
    const emptyEl = document.getElementById("fidelityEmpty");
    const countEl = document.getElementById("fidelityCount");
    const fid = DATA && DATA.fidelity;
    const cases = (fid && fid.cases) || [];

    if (!fid || !fid.available || cases.length === 0) {
      tbody.innerHTML = "";
      countEl.textContent = "0";
      emptyEl.textContent = t("fidelity.pending");
      emptyEl.classList.remove("hidden");
      return;
    }

    const q = fidelityQuery.trim().toLowerCase();
    const filtered = cases.filter((c) => {
      if (activeFidelityCat !== "all" && c.category !== activeFidelityCat) return false;
      if (!q) return true;
      return `${c.name} ${c.category} ${c.target} ${c.metrics}`.toLowerCase().includes(q);
    });

    countEl.textContent = `${filtered.length} / ${cases.length}`;

    if (filtered.length === 0) {
      tbody.innerHTML = "";
      emptyEl.textContent = t("fidelity.noResults");
      emptyEl.classList.remove("hidden");
      return;
    }

    emptyEl.classList.add("hidden");
    tbody.innerHTML = filtered.map((c) => {
      const isPass = c.status === "PASS";
      const chips = [];
      if (c.psnrDisplay) chips.push(`<span class="metric-chip strong">PSNR ${escapeHtml(c.psnrDisplay)}</span>`);
      if (typeof c.ssim === "number" && Number.isFinite(c.ssim)) chips.push(`<span class="metric-chip">SSIM ${c.ssim.toFixed(5)}</span>`);
      if (c.metrics && /diff=0|exact match|SelfDiff=0px/i.test(c.metrics)) {
        chips.push(`<span class="metric-chip strong">Exact 1:1 Parity</span>`);
      }

      return `
        <tr>
          <td>
            <span class="case-title">${escapeHtml(c.name)}</span>
            <span class="cat-badge">${escapeHtml(getFidelityCatLabel(c.category))}</span>
          </td>
          <td><span class="suite-tag">${escapeHtml(c.target || "-")}</span></td>
          <td><span class="status-badge ${isPass ? "status-pass" : "status-fail"}">${escapeHtml(c.status)}</span></td>
          <td><div class="metric-chips">${chips.length ? chips.join("") : '<span class="metric-chip">Structural / Validated</span>'}</div></td>
          <td><div class="metrics-raw">${escapeHtml(c.metrics)}</div></td>
        </tr>`;
    }).join("");
  }

  function renderConformanceGrid() {
    const grid = document.getElementById("conformanceGrid");
    const emptyEl = document.getElementById("conformanceEmpty");
    const conf = DATA && DATA.conformance;
    const suites = (conf && conf.suites) || [];

    if (!conf || !conf.available || suites.length === 0) {
      grid.innerHTML = "";
      emptyEl.classList.remove("hidden");
      return;
    }

    const q = (document.getElementById("globalSearch").value || "").trim().toLowerCase();
    const filtered = suites.filter((s) => {
      if (!q) return true;
      return `${s.name} ${s.standard} ${s.reference} ${s.metrics}`.toLowerCase().includes(q);
    });

    if (filtered.length === 0) {
      grid.innerHTML = "";
      emptyEl.classList.remove("hidden");
      return;
    }

    emptyEl.classList.add("hidden");
    grid.innerHTML = filtered.map((s) => {
      const isPass = s.status === "PASS";
      const pct = s.vectorsTotal > 0 ? Math.min(100, Math.round((s.vectorsPassed / s.vectorsTotal) * 100)) : (isPass ? 100 : 0);
      return `
        <article class="glass-card conf-card">
          <div class="conf-top">
            <div>
              <h3 class="conf-title">${escapeHtml(s.name)}</h3>
              <div class="conf-standard">${escapeHtml(s.standard)}</div>
            </div>
            <span class="status-badge ${isPass ? "status-pass" : "status-fail"}">${escapeHtml(s.status)}</span>
          </div>
          <div class="conf-meta-row">
            <span class="conf-ref">${escapeHtml(t("conformance.reference"))}: ${escapeHtml(s.reference)}</span>
            <span class="conf-vectors">${s.vectorsPassed} / ${s.vectorsTotal} ${escapeHtml(t("conformance.vectors"))}</span>
          </div>
          <div class="conf-progress-track" aria-hidden="true">
            <div class="conf-progress-fill${isPass ? "" : " fail"}" style="width:${pct}%"></div>
          </div>
          <div class="conf-metrics">${escapeHtml(s.metrics)}</div>
        </article>`;
    }).join("");
  }

  function renderReproCommands() {
    const host = document.getElementById("reproCommands");
    host.innerHTML = REPRO_COMMANDS.map((c, idx) => `
      <div class="cmd-box">
        <div class="cmd-label">${escapeHtml(lang === "zh-TW" ? c.labelZh : c.labelEn)}</div>
        <div class="cmd-row">
          <code id="reproCmd_${idx}">${escapeHtml(c.cmd)}</code>
          <button class="copy-btn" type="button" data-copy-target="reproCmd_${idx}">${escapeHtml(t("common.copy"))}</button>
        </div>
      </div>`).join("");
  }

  function copyText(text, btn) {
    const done = () => {
      if (!btn) return;
      const orig = btn.textContent;
      btn.textContent = t("common.copied");
      window.setTimeout(() => { btn.textContent = orig; }, 1400);
    };
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(done).catch(() => fallbackCopy(text, done));
    } else {
      fallbackCopy(text, done);
    }
  }

  function fallbackCopy(text, cb) {
    const ta = document.createElement("textarea");
    ta.value = text;
    ta.style.position = "fixed";
    ta.style.opacity = "0";
    document.body.appendChild(ta);
    ta.select();
    try { document.execCommand("copy"); } catch { /* ignore */ }
    document.body.removeChild(ta);
    cb();
  }

  function renderAll() {
    applyTranslations();
    renderHeroMetaAndKpis();
    renderSpeedCategoryPills();
    renderSpeedBenchmarks();
    renderFidelityCategoryPills();
    renderFidelityTable();
    renderConformanceGrid();
    renderReproCommands();
  }

  function initEvents() {
    document.getElementById("langToggle").addEventListener("click", () => {
      lang = lang === "zh-TW" ? "en" : "zh-TW";
      safeSetStorage("morion.lang", lang);
      try {
        const url = new URL(window.location.href);
        url.searchParams.set("lang", lang);
        window.history.replaceState({}, "", url.toString());
      } catch { /* ignore file:// edge cases */ }
      renderAll();
    });

    document.getElementById("themeToggle").addEventListener("click", () => {
      const curr = document.documentElement.getAttribute("data-theme") || "dark";
      applyTheme(curr === "dark" ? "light" : "dark");
    });

    document.querySelectorAll("#speedModeSwitch .mode-btn").forEach((btn) => {
      btn.addEventListener("click", () => {
        document.querySelectorAll("#speedModeSwitch .mode-btn").forEach((b) => b.classList.remove("active"));
        btn.classList.add("active");
        activeSpeedMode = btn.getAttribute("data-mode") || "all";
        renderSpeedBenchmarks();
      });
    });

    const globalInput = document.getElementById("globalSearch");
    const speedInput = document.getElementById("speedSearch");
    const fidelityInput = document.getElementById("fidelitySearch");

    globalInput.addEventListener("input", (e) => {
      const v = e.target.value;
      speedQuery = v;
      fidelityQuery = v;
      if (speedInput.value !== v) speedInput.value = v;
      if (fidelityInput.value !== v) fidelityInput.value = v;
      renderSpeedBenchmarks();
      renderFidelityTable();
      renderConformanceGrid();
    });

    speedInput.addEventListener("input", (e) => {
      speedQuery = e.target.value;
      renderSpeedBenchmarks();
    });

    fidelityInput.addEventListener("input", (e) => {
      fidelityQuery = e.target.value;
      renderFidelityTable();
    });

    document.body.addEventListener("click", (e) => {
      const btn = e.target.closest(".copy-btn");
      if (!btn) return;
      const targetId = btn.getAttribute("data-copy-target");
      const codeEl = targetId ? document.getElementById(targetId) : null;
      if (codeEl) copyText(codeEl.textContent || "", btn);
    });

    document.addEventListener("keydown", (e) => {
      const activeTag = document.activeElement ? document.activeElement.tagName : "";
      if (e.key === "/" && activeTag !== "INPUT" && activeTag !== "TEXTAREA") {
        e.preventDefault();
        globalInput.focus();
      } else if (e.key === "Escape" && (document.activeElement === globalInput || document.activeElement === speedInput || document.activeElement === fidelityInput)) {
        globalInput.value = "";
        speedInput.value = "";
        fidelityInput.value = "";
        speedQuery = "";
        fidelityQuery = "";
        document.activeElement.blur();
        renderSpeedBenchmarks();
        renderFidelityTable();
        renderConformanceGrid();
      }
    });
  }

  applyTheme(safeGetStorage("morion.theme") || "dark");
  initEvents();
  renderAll();
})();
