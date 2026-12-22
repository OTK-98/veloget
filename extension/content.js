(() => {
  const directMedia = /\.(mp4|m4v|webm|mov|mkv|mp3|m4a|aac|ogg|ogv|wav|flac|m3u8|mpd)$/i;
  const youtube = /(^|\.)(youtube\.com|youtube-nocookie\.com)$/i.test(location.hostname);
  const minimumVideoWidth = 300;
  const ytIdPattern = /^[A-Za-z0-9_-]{6,20}$/;

  let media = null;
  let anchor = null;
  let lastYouTubeKey = "";
  let placementScheduled = false;
  let mutationTimer = 0;
  let prefetchTimer = 0;
  let inspection = 0;
  let hiddenOnPage = false;
  let activeMode = "video";
  let activeContainer = "mp4";
  let selectedOptionId = "";
  let currentInspectionId = "";
  let currentMedia = null;
  let currentPlaylist = null;
  let currentPlaylistMode = "mp4-1080";
  const prefetchedUrls = new Set();

  let ui = {
    lang: "en",
    dir: "ltr",
    prefetchMedia: true,
    preferredQuality: "",
    strings: {
      btnDownloadQualities: "Download Qualities",
      ariaQualityFormat: "Quality and Format",
      btnDownload: "Download",
      btnClose: "Close",
      errExtensionConnect: "Could not connect to the extension.",
      statusInspecting: "Inspecting media and preparing tools...",
      labelAudio: "Audio",
      labelOriginal: "Original quality",
      statusTimedOut: "Inspection timed out. Please try again.",
      statusConfirmDesktop: "Confirm the save folder in the desktop app.",
      statusMediaAdded: "Download added to queue.",
      tabVideo: "Video",
      tabAudio: "Audio",
      formatLabel: "Format",
      playlistTitle: "Playlist",
      playlistVideosCount: "{0} videos",
      playlistDownloadBtn: "Queue Playlist",
      playlistAdded: "Added {0} videos to queue.",
      hideOnPage: "Hide on this page",
      bestQuality: "Best",
      quickDownload: "Quick Download",
      prefetchedReady: "Ready instantly",
      statusOpenVideoPage: "Could not detect this video link from the feed. Open the video post page and try again.",
    },
  };

  function formatStr(template, ...args) {
    let value = String(template ?? "");
    args.forEach((arg, index) => {
      value = value.replace(`{${index}}`, String(arg));
    });
    return value;
  }

  // Trigger button host
  const buttonHost = document.createElement("div");
  buttonHost.style.cssText = "all:initial;display:none;align-items:center;vertical-align:middle";
  const buttonShadow = buttonHost.attachShadow({ mode: "closed" });
  const buttonStyle = document.createElement("style");
  buttonStyle.textContent = `
    :host { display: inline-flex; align-items: center; }
    button {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      width: 36px;
      height: 36px;
      padding: 0;
      border-radius: 50%;
      border: 1px solid rgba(52, 211, 153, 0.42);
      background: rgba(255, 255, 255, 0.1);
      color: #6ee7b7;
      font-family: system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
      cursor: pointer;
      transition: background-color .15s ease, border-color .15s ease, opacity .18s ease, transform .1s ease;
    }
    button.light {
      border-color: rgba(15, 109, 85, 0.3);
      background: rgba(0, 0, 0, 0.06);
      color: #0f6d55;
    }
    button.shorts {
      width: 44px;
      height: 44px;
      border-color: rgba(34, 211, 238, 0.45);
      background: rgba(15, 23, 42, 0.78);
      color: #67e8f9;
      backdrop-filter: blur(8px);
      margin-bottom: 12px;
    }
    button.floating {
      background: rgba(15, 23, 42, 0.88);
      border-color: rgba(52, 211, 153, 0.5);
      color: #6ee7b7;
      box-shadow: 0 4px 14px rgba(0, 0, 0, 0.45);
      backdrop-filter: blur(8px);
      opacity: 0.35;
    }
    button.floating.active,
    button.floating:hover,
    button.floating:focus-visible {
      opacity: 1;
    }
    button.playlist-pill {
      width: auto;
      height: 36px;
      padding: 0 14px;
      border-radius: 999px;
      gap: 7px;
      font: 600 13px system-ui, -apple-system, sans-serif;
      background: linear-gradient(135deg, rgba(14, 116, 144, 0.92), rgba(16, 185, 129, 0.92));
      border-color: rgba(110, 231, 183, 0.45);
      color: #f8fafc;
      box-shadow: 0 4px 14px rgba(0, 0, 0, 0.35);
      opacity: 1;
    }
    button:hover {
      background: rgba(52, 211, 153, 0.22);
      border-color: #6ee7b7;
    }
    button.light:hover {
      background: rgba(15, 109, 85, 0.14);
      border-color: #0f6d55;
    }
    button.playlist-pill:hover {
      filter: brightness(1.08);
      background: linear-gradient(135deg, rgba(14, 116, 144, 0.95), rgba(16, 185, 129, 0.95));
    }
    button:active { transform: scale(0.95); }
    button:focus-visible { outline: 2px solid #22d3ee; outline-offset: 2px; }
    svg { width: 18px; height: 18px; display: block; pointer-events: none; flex-shrink: 0; }
    button.shorts svg { width: 20px; height: 20px; }
    .btn-label { white-space: nowrap; }
  `;
  const button = document.createElement("button");
  button.type = "button";
  button.setAttribute("aria-expanded", "false");

  const svgNs = "http://www.w3.org/2000/svg";
  const icon = document.createElementNS(svgNs, "svg");
  icon.setAttribute("viewBox", "0 0 24 24");
  icon.setAttribute("fill", "none");
  icon.setAttribute("stroke", "currentColor");
  icon.setAttribute("stroke-width", "2.15");
  icon.setAttribute("stroke-linecap", "round");
  icon.setAttribute("stroke-linejoin", "round");
  const iconPath = document.createElementNS(svgNs, "path");
  iconPath.setAttribute("d", "M12 3v11m0 0l-4.5-4.5M12 14l4.5-4.5M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2");
  icon.append(iconPath);
  const buttonLabel = document.createElement("span");
  buttonLabel.className = "btn-label";
  buttonLabel.hidden = true;
  button.append(icon, buttonLabel);
  buttonShadow.append(buttonStyle, button);

  // Dropdown panel host
  const panelHost = document.createElement("div");
  panelHost.style.cssText = "all:initial;position:fixed;z-index:2147483647;display:none";
  const panelShadow = panelHost.attachShadow({ mode: "closed" });
  const panelStyle = document.createElement("style");
  panelStyle.textContent = `
    :host { font: 13px system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; color-scheme: dark; }
    * { box-sizing: border-box; }
    [hidden] { display: none !important; }
    section {
      font-family: system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
      color: #f1f5f9;
      background: #0f172a;
      border: 1px solid #334155;
      border-radius: 14px;
      padding: 12px;
      width: min(320px, 90vw);
      box-shadow: 0 18px 42px rgba(0, 0, 0, 0.62);
    }
    section button {
      font-family: system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
    }
    .header {
      display: flex;
      align-items: flex-start;
      gap: 9px;
      margin-bottom: 10px;
    }
    .brand-mark {
      width: 24px;
      height: 24px;
      flex-shrink: 0;
      border-radius: 7px;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      background: linear-gradient(135deg, #22d3ee, #34d399);
      color: #082f49;
      margin-top: 1px;
    }
    .brand-mark svg { width: 14px; height: 14px; }
    .title-wrap { flex: 1; min-width: 0; }
    .title {
      margin: 0;
      font-size: 13px;
      font-weight: 600;
      line-height: 1.32;
      display: -webkit-box;
      -webkit-line-clamp: 2;
      -webkit-box-orient: vertical;
      overflow: hidden;
      overflow-wrap: anywhere;
      color: #f8fafc;
    }
    .subtitle {
      margin-top: 3px;
      font-size: 11px;
      color: #34d399;
      font-weight: 500;
    }
    .icon-close {
      width: 26px;
      height: 26px;
      border-radius: 7px;
      border: 1px solid transparent;
      background: transparent;
      color: #94a3b8;
      cursor: pointer;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      font-size: 18px;
      line-height: 1;
      flex-shrink: 0;
      padding: 0;
    }
    .icon-close:hover { background: #1e293b; color: #f8fafc; }
    .status-box {
      display: flex;
      align-items: center;
      gap: 9px;
      padding: 10px;
      border-radius: 10px;
      background: #1e293b;
      border: 1px solid #334155;
      color: #cbd5e1;
      font-size: 12.5px;
      line-height: 1.38;
      margin-bottom: 10px;
      overflow-wrap: anywhere;
    }
    .status-box.ok { border-color: rgba(52, 211, 153, 0.45); color: #d1fae5; background: rgba(16, 185, 129, 0.12); }
    .status-box.error { border-color: rgba(244, 63, 94, 0.45); color: #ffe4e6; background: rgba(225, 29, 72, 0.12); }
    .spinner {
      width: 16px;
      height: 16px;
      border: 2px solid rgba(34, 211, 238, 0.25);
      border-top-color: #22d3ee;
      border-radius: 50%;
      flex-shrink: 0;
      animation: spin 0.7s linear infinite;
    }
    @keyframes spin { to { transform: rotate(360deg); } }
    .tabs {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 4px;
      background: #020617;
      border: 1px solid #1e293b;
      border-radius: 10px;
      padding: 3px;
      margin-bottom: 8px;
    }
    .tab {
      border: 0;
      background: transparent;
      color: #94a3b8;
      font: inherit;
      font-size: 12.5px;
      font-weight: 600;
      padding: 6px 8px;
      border-radius: 7px;
      cursor: pointer;
    }
    .tab.active {
      background: #1e293b;
      color: #f8fafc;
      box-shadow: inset 0 0 0 1px rgba(34, 211, 238, 0.35);
    }
    .format-row {
      display: flex;
      align-items: center;
      justify-content: space-between;
      margin-bottom: 8px;
      font-size: 12px;
      color: #94a3b8;
    }
    .pills { display: inline-flex; gap: 5px; }
    .pill {
      border: 1px solid #334155;
      background: #1e293b;
      color: #cbd5e1;
      border-radius: 999px;
      padding: 3px 10px;
      font: inherit;
      font-size: 11px;
      font-weight: 600;
      cursor: pointer;
    }
    .pill.active {
      background: rgba(34, 211, 238, 0.16);
      border-color: #22d3ee;
      color: #67e8f9;
    }
    .quality-list {
      display: flex;
      flex-direction: column;
      gap: 5px;
      max-height: 220px;
      overflow-y: auto;
      padding-inline-end: 2px;
      margin-bottom: 10px;
    }
    .quality-list::-webkit-scrollbar { width: 5px; }
    .quality-list::-webkit-scrollbar-thumb { background: #334155; border-radius: 999px; }
    .q-row {
      display: flex;
      align-items: center;
      gap: 8px;
      width: 100%;
      padding: 8px 10px;
      border-radius: 10px;
      border: 1px solid #1e293b;
      background: #162235;
      color: #f1f5f9;
      font: inherit;
      cursor: pointer;
      text-align: start;
      transition: background-color .12s ease, border-color .12s ease;
    }
    .q-row:hover { background: #1e2d45; border-color: #475569; }
    .q-row.selected {
      background: rgba(16, 185, 129, 0.14);
      border-color: #34d399;
    }
    .q-badge {
      font-size: 10.5px;
      font-weight: 700;
      letter-spacing: 0.02em;
      padding: 2px 6px;
      border-radius: 6px;
      background: #0f172a;
      color: #22d3ee;
      border: 1px solid rgba(34, 211, 238, 0.35);
      min-width: 34px;
      text-align: center;
      flex-shrink: 0;
    }
    .q-badge.uhd { color: #fde047; border-color: rgba(253, 224, 71, 0.4); }
    .q-badge.audio { color: #c4b5fd; border-color: rgba(196, 181, 253, 0.4); }
    .q-label { flex: 1; font-weight: 600; font-size: 13px; color: #f8fafc; }
    .q-size { font-size: 11.5px; color: #94a3b8; direction: ltr; }
    .primary-btn {
      width: 100%;
      border: 0;
      border-radius: 10px;
      padding: 9px 12px;
      font: inherit;
      font-size: 13px;
      font-weight: 700;
      cursor: pointer;
      color: #042f2e;
      background: linear-gradient(135deg, #22d3ee, #34d399);
      transition: filter .12s ease, opacity .12s ease;
    }
    .primary-btn:hover { filter: brightness(1.06); }
    .primary-btn:disabled { opacity: 0.55; cursor: wait; }
    .footer-link {
      display: block;
      width: 100%;
      margin-top: 8px;
      border: 0;
      background: transparent;
      color: #64748b;
      font: inherit;
      font-size: 11.5px;
      cursor: pointer;
      text-align: center;
      padding: 2px;
    }
    .footer-link:hover { color: #cbd5e1; text-decoration: underline; }
  `;

  const panel = document.createElement("section");
  panel.hidden = true;

  const header = document.createElement("div");
  header.className = "header";
  const brandMark = document.createElement("span");
  brandMark.className = "brand-mark";
  const brandSvg = document.createElementNS(svgNs, "svg");
  brandSvg.setAttribute("viewBox", "0 0 24 24");
  brandSvg.setAttribute("fill", "none");
  brandSvg.setAttribute("stroke", "currentColor");
  brandSvg.setAttribute("stroke-width", "2.6");
  brandSvg.setAttribute("stroke-linecap", "round");
  brandSvg.setAttribute("stroke-linejoin", "round");
  const brandPath = document.createElementNS(svgNs, "path");
  brandPath.setAttribute("d", "M12 4v11m0 0l-4-4m4 4l4-4M5 19h14");
  brandSvg.append(brandPath);
  brandMark.append(brandSvg);

  const titleWrap = document.createElement("div");
  titleWrap.className = "title-wrap";
  const titleEl = document.createElement("h2");
  titleEl.className = "title";
  const subtitleEl = document.createElement("div");
  subtitleEl.className = "subtitle";
  subtitleEl.hidden = true;
  titleWrap.append(titleEl, subtitleEl);

  const closeBtn = document.createElement("button");
  closeBtn.type = "button";
  closeBtn.className = "icon-close";
  closeBtn.textContent = "×";
  header.append(brandMark, titleWrap, closeBtn);

  const statusBox = document.createElement("div");
  statusBox.className = "status-box";
  statusBox.setAttribute("role", "status");
  const spinner = document.createElement("span");
  spinner.className = "spinner";
  const statusText = document.createElement("span");
  statusBox.append(spinner, statusText);

  const tabs = document.createElement("div");
  tabs.className = "tabs";
  const tabVideo = document.createElement("button");
  tabVideo.type = "button";
  tabVideo.className = "tab active";
  const tabAudio = document.createElement("button");
  tabAudio.type = "button";
  tabAudio.className = "tab";
  tabs.append(tabVideo, tabAudio);

  const formatRow = document.createElement("div");
  formatRow.className = "format-row";
  const formatLabel = document.createElement("span");
  const formatPills = document.createElement("div");
  formatPills.className = "pills";
  const pillMp4 = document.createElement("button");
  pillMp4.type = "button";
  pillMp4.className = "pill active";
  pillMp4.textContent = "MP4";
  const pillMkv = document.createElement("button");
  pillMkv.type = "button";
  pillMkv.className = "pill";
  pillMkv.textContent = "MKV";
  formatPills.append(pillMp4, pillMkv);
  formatRow.append(formatLabel, formatPills);

  const qualityList = document.createElement("div");
  qualityList.className = "quality-list";

  const enqueueBtn = document.createElement("button");
  enqueueBtn.type = "button";
  enqueueBtn.className = "primary-btn";

  const hidePageBtn = document.createElement("button");
  hidePageBtn.type = "button";
  hidePageBtn.className = "footer-link";
  hidePageBtn.hidden = true;

  panel.append(header, statusBox, tabs, formatRow, qualityList, enqueueBtn, hidePageBtn);
  panelShadow.append(panelStyle, panel);

  const resizeObserver = new ResizeObserver(updatePlacement);

  function applyUi() {
    panel.lang = button.lang = ui.lang;
    panel.dir = button.dir = ui.dir;
    const ytState = youtubeState();
    const label = ytState?.mode === "playlist" ? ui.strings.playlistTitle : ui.strings.btnDownloadQualities;
    button.title = label;
    button.setAttribute("aria-label", label);
    buttonLabel.textContent = ui.strings.playlistTitle;
    closeBtn.title = ui.strings.btnClose;
    closeBtn.setAttribute("aria-label", ui.strings.btnClose);
    tabVideo.textContent = ui.strings.tabVideo;
    tabAudio.textContent = ui.strings.tabAudio;
    formatLabel.textContent = ui.strings.formatLabel;
    qualityList.setAttribute("aria-label", ui.strings.ariaQualityFormat);
    hidePageBtn.textContent = ui.strings.hideOnPage;
    hidePageBtn.hidden = youtube;
    if (currentPlaylist) {
      enqueueBtn.textContent = ui.strings.playlistDownloadBtn;
      renderPlaylistOptions();
    } else {
      enqueueBtn.textContent = ui.strings.btnDownload;
      if (currentMedia) renderMediaOptions();
    }
  }

  async function syncLanguage() {
    try {
      const response = await chrome.runtime.sendMessage({ type: "get-i18n" });
      if (response && !response.error && response.strings) {
        ui = { ...ui, ...response };
        applyUi();
      }
    } catch {
      // Keep current strings if background is temporarily unavailable.
    }
  }

  chrome.runtime.onMessage.addListener((message) => {
    if (message?.type === "i18n-updated" && message.strings) {
      ui = { ...ui, lang: message.lang, dir: message.dir, strings: message.strings };
      applyUi();
    }
  });

  applyUi();
  void syncLanguage();

  function youtubeState() {
    if (!youtube || window !== window.top) return null;
    if (location.pathname === "/watch") {
      const id = new URLSearchParams(location.search).get("v");
      if (id && ytIdPattern.test(id)) {
        return { mode: "watch", id, url: `https://www.youtube.com/watch?v=${id}` };
      }
    }
    const shortsMatch = location.pathname.match(/^\/shorts\/([A-Za-z0-9_-]{6,20})(?:\/|$)/);
    if (shortsMatch) {
      const id = shortsMatch[1];
      return { mode: "shorts", id, url: `https://www.youtube.com/watch?v=${id}` };
    }
    if (location.pathname === "/playlist") {
      const listId = new URLSearchParams(location.search).get("list");
      if (listId && /^[A-Za-z0-9_-]{6,80}$/.test(listId)) {
        return { mode: "playlist", id: listId, url: `https://www.youtube.com/playlist?list=${listId}` };
      }
    }
    return null;
  }

  function extractTikTokVideoId(el, card) {
    const idAttrs = ["id", "data-item-id", "data-aweme-id", "data-video-id", "data-xgplayerid"];
    const longId = /(\d{17,20})/;
    const wrapperPattern = /xgwrapper-\d+-(\d{17,20})/;

    const inspectNode = (node) => {
      if (!node || typeof node.getAttribute !== "function") return null;
      for (const attr of idAttrs) {
        const val = node.getAttribute(attr);
        if (!val) continue;
        const wm = val.match(wrapperPattern);
        if (wm) return wm[1];
        if (attr !== "id" && /^\d{17,20}$/.test(val)) return val;
        const lm = val.match(longId);
        if (lm && (attr !== "id" || /xgwrapper|item|video|aweme/i.test(val))) return lm[1];
      }
      return null;
    };

    let node = el;
    for (let i = 0; i < 14 && node && node !== document.body && node !== document.documentElement; i++) {
      const found = inspectNode(node);
      if (found) return found;
      node = node.parentElement;
    }

    if (card) {
      const wrappers = card.querySelectorAll('[id^="xgwrapper-"], [data-item-id], [data-aweme-id], [data-video-id]');
      for (const wrapper of wrappers) {
        const found = inspectNode(wrapper);
        if (found) return found;
      }
    }

    const sources = [el?.currentSrc, ...(el?.querySelectorAll?.("source") ? [...el.querySelectorAll("source")].map((s) => s.src) : [])];
    for (const rawSrc of sources) {
      if (!rawSrc) continue;
      try {
        const srcUrl = new URL(rawSrc, location.href);
        for (const param of ["item_id", "aweme_id", "vid"]) {
          const val = srcUrl.searchParams.get(param);
          if (val && /^\d{17,20}$/.test(val)) return val;
        }
      } catch {
        // Ignore unparseable media src.
      }
    }

    return null;
  }

  function findCard(el, selector, maxLevels) {
    if (el?.closest) {
      const matched = el.closest(selector);
      if (matched && matched !== document.body && matched !== document.documentElement) return matched;
    }
    let node = el;
    for (let i = 0; i < maxLevels && node?.parentElement &&
      node.parentElement !== document.body && node.parentElement !== document.documentElement; i++) {
      const tag = node.parentElement.tagName;
      if (tag === "MAIN") break;
      node = node.parentElement;
    }
    return node && node !== document.body && node !== document.documentElement ? node : null;
  }

  function resolveFeedMediaUrl(el) {
    const host = location.hostname.toLowerCase();
    const path = location.pathname;

    if (/(^|\.)tiktok\.com$/.test(host)) {
      if (/^\/(@[^/]+\/(video|photo)\/\d+|t\/[A-Za-z0-9]+)/.test(path)) {
        return location.href;
      }
      const card = findCard(
        el,
        'article, [data-e2e="recommend-list-item-container"], [data-scroll-index], [class*="DivItemContainer"], [class*="ItemContainer"], [class*="VideoCard"]',
        14
      );
      if (card) {
        const links = card.querySelectorAll('a[href*="/video/"]');
        for (const link of links) {
          try {
            const resolved = new URL(link.getAttribute("href"), location.origin);
            const match = resolved.pathname.match(/^(\/@[^/?#]+\/video\/\d+)/);
            if (match) return `https://www.tiktok.com${match[1]}`;
          } catch {
            // Skip invalid links.
          }
        }
      }
      const videoId = extractTikTokVideoId(el, card);
      if (videoId) {
        let handle = "@_";
        if (card) {
          const authorLink = card.querySelector('a[href^="/@"]');
          const hm = authorLink?.getAttribute("href")?.match(/^\/(@[^/?#]+)/);
          if (hm) handle = hm[1];
        }
        return `https://www.tiktok.com/${handle}/video/${videoId}`;
      }
      if (path === "/" || /^\/(foryou|following|explore|friends)\/?$/i.test(path)) {
        return null;
      }
      return undefined;
    }

    if (/(^|\.)instagram\.com$/.test(host)) {
      if (/^\/(reel|reels|p)\//.test(path)) return location.href;
      const card = findCard(el, "article", 10);
      if (card) {
        const link = card.querySelector('a[href*="/reel/"], a[href*="/reels/"], a[href*="/p/"]');
        if (link) {
          try { return new URL(link.getAttribute("href"), location.origin).href; } catch {}
        }
      }
      return path === "/" ? null : undefined;
    }

    if (/(^|\.)(x|twitter)\.com$/.test(host)) {
      if (/\/status\/\d+/.test(path)) return location.href;
      const card = findCard(el, 'article[data-testid="tweet"], article', 12);
      if (card) {
        const links = card.querySelectorAll('a[href*="/status/"]');
        for (const link of links) {
          try {
            const resolved = new URL(link.getAttribute("href"), location.origin);
            if (/^\/[^/]+\/status\/\d+/.test(resolved.pathname)) return resolved.href;
          } catch {}
        }
      }
      return path === "/" || path === "/home" ? null : undefined;
    }

    if (/(^|\.)facebook\.com$/.test(host)) {
      const current = cleanFacebookUrl(location.href);
      if (current.url) return current.url;
      return extractFacebookFeedUrl(el);
    }

    return undefined;
  }

  function cleanFacebookUrl(rawHref) {
    if (!rawHref || rawHref === "#") return { url: null, priority: 0 };
    try {
      const resolved = new URL(rawHref, location.origin);
      if (!/(^|\.)facebook\.com$/i.test(resolved.hostname)) return { url: null, priority: 0 };
      for (const key of [...resolved.searchParams.keys()]) {
        if (/^(__cft__|__tn__|rdid|share_url|mibextid|locale|paipv|eav|comment_id|reply_comment_id)/i.test(key)) {
          resolved.searchParams.delete(key);
        }
      }
      const p = resolved.pathname;
      const vParam = resolved.searchParams.get("v");
      const storyFbid = resolved.searchParams.get("story_fbid");

      if (/^\/reel\/\d+/.test(p) ||
          /\/videos\/\d+/.test(p) ||
          /^\/share\/[vr]\/[A-Za-z0-9_-]+/.test(p) ||
          (/^\/watch\/?$/.test(p) && vParam && /^\d{6,}$/.test(vParam)) ||
          (vParam && /^\d{8,}$/.test(vParam))) {
        return { url: resolved.href, priority: 1 };
      }
      if (/\/posts\/(pfbid[A-Za-z0-9]+|\d+)/.test(p) ||
          /^\/share\/p\/[A-Za-z0-9_-]+/.test(p) ||
          (/^\/(permalink|story)\.php$/.test(p) && Boolean(storyFbid)) ||
          /^\/groups\/[^/]+\/(posts|permalink)\/\d+/.test(p)) {
        return { url: resolved.href, priority: 2 };
      }
    } catch {
      // Ignore malformed hrefs.
    }
    return { url: null, priority: 0 };
  }

  function findFacebookCard(el) {
    let best = null;
    let node = el;
    for (let i = 0; i < 35 && node && node !== document.body && node !== document.documentElement; i++) {
      if (node.getAttribute?.("role") === "feed" || node.tagName === "MAIN") break;
      if (node.hasAttribute?.("aria-posinset") ||
          node.getAttribute?.("data-pagelet")?.startsWith("FeedUnit") ||
          node.getAttribute?.("role") === "article") {
        best = node;
      }
      node = node.parentElement;
    }
    return best ?? findCard(el, '[aria-posinset], [data-pagelet^="FeedUnit"], [role="article"]', 20);
  }

  function extractFacebookFeedUrl(el) {
    const card = findFacebookCard(el);
    if (!card) return null;
    let fallback = null;
    const links = card.querySelectorAll("a[href]");
    for (const link of links) {
      const candidate = cleanFacebookUrl(link.getAttribute("href"));
      if (candidate.priority === 1) return candidate.url;
      if (candidate.priority === 2 && !fallback) fallback = candidate.url;
    }
    return fallback;
  }

  async function hydrateFacebookFeedUrl(el) {
    const existing = extractFacebookFeedUrl(el);
    if (existing) return existing;
    const card = findFacebookCard(el);
    if (!card) return null;
    const placeholders = [...card.querySelectorAll('a[href="#"]')].slice(0, 12);
    for (const link of placeholders) {
      try {
        link.dispatchEvent(new PointerEvent("pointerenter", { bubbles: true }));
        link.dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        link.dispatchEvent(new FocusEvent("focus", { bubbles: true }));
        link.dispatchEvent(new FocusEvent("blur", { bubbles: true }));
      } catch {
        // Ignore synthetic event errors.
      }
    }
    await new Promise((resolve) => setTimeout(resolve, 90));
    return extractFacebookFeedUrl(el);
  }

  function mediaUrl(el) {
    if (youtube) return youtubeState()?.url ?? null;
    if (!el) return null;
    if (el.currentSrc) {
      try {
        const src = new URL(el.currentSrc);
        if (["http:", "https:"].includes(src.protocol) && directMedia.test(src.pathname)) return src.href;
      } catch {
        // Fallback to feed / page URL.
      }
    }
    const feedUrl = resolveFeedMediaUrl(el);
    if (feedUrl !== undefined) return feedUrl;
    return ["http:", "https:"].includes(location.protocol) ? location.href : null;
  }

  function findFirstVisible(selectors) {
    for (const selector of selectors) {
      const el = document.querySelector(selector);
      if (el && el.getBoundingClientRect().height > 0) return el;
    }
    return null;
  }

  function findYouTubeAnchor(mode) {
    if (mode === "watch") {
      return findFirstVisible([
        "ytd-watch-metadata #actions #top-level-buttons-computed",
        "ytd-watch-metadata #actions ytd-menu-renderer #top-level-buttons-computed",
        "#actions-inner #top-level-buttons-computed",
        "#menu-container #top-level-buttons-computed",
      ]);
    }
    if (mode === "shorts") {
      return findFirstVisible([
        "ytd-reel-video-renderer[is-active] #actions",
        "ytd-reel-video-renderer[is-active] ytd-reel-player-overlay-renderer #actions",
        "#shorts-player #actions",
      ]);
    }
    if (mode === "playlist") {
      return findFirstVisible([
        "yt-page-header-renderer .ytFlexibleActionsViewModelActionRow",
        "ytd-playlist-header-renderer .metadata-action-bar",
        "ytd-playlist-header-renderer #buttons",
      ]);
    }
    return null;
  }

  function updateButtonTheme(mode = "watch", floating = false) {
    button.classList.remove("light", "floating", "shorts", "playlist-pill");
    buttonLabel.hidden = true;
    if (mode === "playlist") {
      button.classList.add("playlist-pill");
      buttonLabel.hidden = false;
      buttonLabel.textContent = ui.strings.playlistTitle;
      return;
    }
    if (mode === "shorts" && !floating) {
      button.classList.add("shorts");
      return;
    }
    if (youtube && !floating) {
      const isDark = document.documentElement.hasAttribute("dark") ||
        getComputedStyle(document.documentElement).colorScheme?.includes("dark");
      button.classList.toggle("light", !isDark);
    } else {
      button.classList.add("floating");
    }
  }

  function positionPanel() {
    if (panel.hidden) return;
    if (!buttonHost.isConnected || buttonHost.style.display === "none") {
      hidePanel();
      return;
    }
    const rect = button.getBoundingClientRect();
    const panelWidth = Math.min(320, innerWidth * 0.9);
    let left = ui.dir === "rtl" ? rect.right - panelWidth : rect.left;
    if (rect.left > innerWidth * 0.65) {
      left = rect.right - panelWidth;
    }
    left = Math.max(8, Math.min(left, innerWidth - panelWidth - 8));
    panelHost.style.left = `${left}px`;
    const spaceBelow = innerHeight - rect.bottom;
    if (spaceBelow < 240 && rect.top > spaceBelow) {
      panelHost.style.top = "auto";
      panelHost.style.bottom = `${Math.max(8, innerHeight - rect.top + 8)}px`;
    } else {
      panelHost.style.bottom = "auto";
      panelHost.style.top = `${Math.max(8, rect.bottom + 8)}px`;
    }
    panelHost.style.display = "block";
  }

  function schedulePrefetch(url, delayMs = 0) {
    if (!url || ui.prefetchMedia === false || prefetchedUrls.has(url)) return;
    const ytState = youtubeState();
    if (ytState?.mode === "playlist") return;
    clearTimeout(prefetchTimer);
    prefetchTimer = setTimeout(() => {
      if (prefetchedUrls.has(url)) return;
      prefetchedUrls.add(url);
      void chrome.runtime.sendMessage({ type: "media-prefetch", url }).catch(() => {});
    }, delayMs);
  }

  function setTarget(targetAnchor, element, inlineMode = false, ytMode = "watch") {
    const parent = inlineMode ? targetAnchor : document.documentElement;
    if (targetAnchor === anchor && element === media && (!targetAnchor || buttonHost.parentElement === parent)) return;
    hidePanel();
    resizeObserver.disconnect();
    anchor = targetAnchor;
    media = element;
    if (!anchor && !youtube) {
      buttonHost.remove();
      return;
    }
    if (anchor) resizeObserver.observe(anchor);
    if (media && media !== anchor) resizeObserver.observe(media);
    if (inlineMode && targetAnchor) {
      buttonHost.style.position = "static";
      buttonHost.style.top = "auto";
      buttonHost.style.left = "auto";
      buttonHost.style.right = "auto";
      buttonHost.style.bottom = "auto";
      buttonHost.style.marginInlineStart = ytMode === "shorts" ? "0" : "8px";
      buttonHost.style.zIndex = "auto";
      if (ytMode === "shorts") {
        targetAnchor.prepend(buttonHost);
      } else {
        targetAnchor.append(buttonHost);
      }
    } else {
      buttonHost.style.position = "fixed";
      buttonHost.style.marginInlineStart = "0";
      buttonHost.style.zIndex = "2147483647";
      document.documentElement.append(buttonHost);
    }
    if (!panelHost.isConnected) document.documentElement.append(panelHost);
  }

  function placeYouTube() {
    if (hiddenOnPage) return;
    const ytState = youtubeState();
    if (!ytState) {
      if (lastYouTubeKey) {
        lastYouTubeKey = "";
        hidePanel();
      }
      buttonHost.style.display = "none";
      return;
    }
    const key = `${ytState.mode}:${ytState.id}`;
    const samePage = key === lastYouTubeKey;
    if (samePage && buttonHost.isConnected && buttonHost.style.display !== "none" &&
        (!anchor || (anchor.isConnected && anchor.getBoundingClientRect().height > 0))) {
      updateButtonTheme(ytState.mode, !anchor);
      if (!panel.hidden) positionPanel();
      return;
    }

    if (!samePage) {
      lastYouTubeKey = key;
      hidePanel();
      if (ytState.mode !== "playlist") {
        schedulePrefetch(ytState.url, 1200);
      }
    }

    const foundAnchor = findYouTubeAnchor(ytState.mode);
    const useInline = Boolean(foundAnchor);
    setTarget(foundAnchor, null, useInline, ytState.mode);
    updateButtonTheme(ytState.mode, !useInline);
    if (!useInline) {
      buttonHost.style.top = ytState.mode === "playlist" ? "76px" : "84px";
      buttonHost.style.left = "auto";
      buttonHost.style.right = "20px";
      buttonHost.style.bottom = "auto";
    }
    button.title = ytState.mode === "playlist" ? ui.strings.playlistTitle : ui.strings.btnDownloadQualities;
    button.setAttribute("aria-label", button.title);
    buttonHost.style.display = "inline-flex";
    positionPanel();
  }

  function place() {
    if (hiddenOnPage) {
      buttonHost.style.display = "none";
      hidePanel();
      return;
    }
    if (youtube) {
      placeYouTube();
      return;
    }
    if (!anchor?.isConnected || !media?.isConnected || !["http:", "https:"].includes(location.protocol)) {
      buttonHost.style.display = "none";
      hidePanel();
      return;
    }
    const rect = anchor.getBoundingClientRect();
    const video = media instanceof HTMLVideoElement;
    const mediaWidth = anchor === media ? rect.width : media.getBoundingClientRect().width;
    if (rect.width < 100 || (video && mediaWidth < minimumVideoWidth) || rect.height < 28 ||
        rect.bottom < 25 || rect.top >= innerHeight || rect.right < 100 || rect.left >= innerWidth - 70) {
      if (!panel.hidden) hidePanel();
      buttonHost.style.display = "none";
      return;
    }
    updateButtonTheme("watch", true);
    buttonHost.style.right = "auto";
    buttonHost.style.bottom = "auto";
    buttonHost.style.left = `${Math.max(8, Math.min(rect.left + 8, innerWidth - 48))}px`;
    buttonHost.style.top = `${Math.max(8, rect.top + 8)}px`;
    buttonHost.style.display = "inline-flex";
    positionPanel();
  }

  function updatePlacement() {
    if (hiddenOnPage || (!youtube && !media) || placementScheduled) return;
    placementScheduled = true;
    requestAnimationFrame(() => {
      placementScheduled = false;
      place();
    });
  }

  function showMedia(target) {
    if (hiddenOnPage || !(target instanceof HTMLMediaElement) || !panel.hidden) return;
    if (target instanceof HTMLVideoElement && target.getBoundingClientRect().width < minimumVideoWidth) return;
    setTarget(target, target, false, "watch");
    place();
  }

  function show(event) {
    const target = event.composedPath()[0];
    const el = target instanceof HTMLMediaElement ? target : event.target;
    showMedia(el);
    if (el instanceof HTMLMediaElement) {
      button.classList.add("active");
    }
  }

  function setStatus(text, { loading = false, kind = "" } = {}) {
    statusBox.hidden = !text;
    statusBox.className = `status-box${kind ? ` ${kind}` : ""}`;
    spinner.hidden = !loading;
    statusText.textContent = text;
  }

  function hidePanel() {
    inspection++;
    panel.hidden = true;
    panelHost.style.display = "none";
    button.setAttribute("aria-expanded", "false");
  }

  async function request(type, args) {
    const result = await chrome.runtime.sendMessage({ type, ...args });
    if (!result) throw new Error(ui.strings.errExtensionConnect);
    if (result.error) throw new Error(result.error);
    return result;
  }

  function displayHeight(entry) {
    return entry.width && entry.height ? Math.min(entry.width, entry.height) : entry.height;
  }

  function qualityBadge(height, container) {
    if (container === "mp3" || container === "m4a") return { text: container.toUpperCase(), cls: "audio" };
    if (!height) return { text: "HD", cls: "" };
    if (height >= 2160) return { text: "4K", cls: "uhd" };
    if (height >= 1440) return { text: "2K", cls: "uhd" };
    if (height >= 1080) return { text: "FHD", cls: "" };
    if (height >= 720) return { text: "HD", cls: "" };
    return { text: "SD", cls: "" };
  }

  function choosePreferredOption(options, mode, container) {
    const matching = options.filter((opt) =>
      mode === "audio"
        ? opt.container === "mp3" || opt.container === "m4a"
        : opt.container === container
    );
    if (matching.length === 0) return "";
    const pref = ui.preferredQuality || "";
    const exact = matching.find((opt) => opt.id === pref);
    if (exact) return exact.id;
    const prefHeightMatch = pref.match(/-(\d{2,5})$/);
    if (mode === "video" && prefHeightMatch) {
      const targetHeight = Number(prefHeightMatch[1]);
      const bestBelow = matching
        .filter((opt) => {
          const res = displayHeight(opt);
          return res && res <= targetHeight;
        })
        .sort((a, b) => displayHeight(b) - displayHeight(a))[0];
      if (bestBelow) return bestBelow.id;
    }
    return matching[0].id;
  }

  function renderMediaOptions() {
    if (!currentMedia) return;
    const videoOptions = currentMedia.options.filter((opt) => opt.container === "mp4" || opt.container === "mkv");
    const audioOptions = currentMedia.options.filter((opt) => opt.container === "mp3" || opt.container === "m4a");

    const hasVideo = videoOptions.length > 0;
    const hasAudio = audioOptions.length > 0;
    if (activeMode === "video" && !hasVideo) activeMode = "audio";
    if (activeMode === "audio" && !hasAudio) activeMode = "video";

    tabVideo.hidden = !hasVideo;
    tabAudio.hidden = !hasAudio;
    tabs.hidden = !hasVideo && !hasAudio;
    tabVideo.classList.toggle("active", activeMode === "video");
    tabAudio.classList.toggle("active", activeMode === "audio");

    const hasMp4 = videoOptions.some((opt) => opt.container === "mp4");
    const hasMkv = videoOptions.some((opt) => opt.container === "mkv");
    if (activeContainer === "mp4" && !hasMp4 && hasMkv) activeContainer = "mkv";
    if (activeContainer === "mkv" && !hasMkv && hasMp4) activeContainer = "mp4";
    formatRow.hidden = activeMode !== "video" || !(hasMp4 && hasMkv);
    pillMp4.classList.toggle("active", activeContainer === "mp4");
    pillMkv.classList.toggle("active", activeContainer === "mkv");

    const visible = activeMode === "audio"
      ? audioOptions
      : videoOptions.filter((opt) => opt.container === activeContainer);

    if (!visible.some((opt) => opt.id === selectedOptionId)) {
      selectedOptionId = choosePreferredOption(currentMedia.options, activeMode, activeContainer);
    }

    qualityList.replaceChildren(...visible.map((entry) => {
      const row = document.createElement("button");
      row.type = "button";
      row.className = `q-row${entry.id === selectedOptionId ? " selected" : ""}`;
      const res = displayHeight(entry);
      const badgeInfo = qualityBadge(res, entry.container);
      const badge = document.createElement("span");
      badge.className = `q-badge${badgeInfo.cls ? ` ${badgeInfo.cls}` : ""}`;
      badge.textContent = badgeInfo.text;

      const label = document.createElement("span");
      label.className = "q-label";
      label.textContent = res
        ? `${res}p ${entry.container.toUpperCase()}`
        : entry.container === "mp3" || entry.container === "m4a"
          ? `${ui.strings.labelAudio} · ${entry.container.toUpperCase()}`
          : `${ui.strings.labelOriginal} · ${entry.container.toUpperCase()}`;

      const size = document.createElement("span");
      size.className = "q-size";
      size.textContent = entry.approximateSize ? `≈ ${Math.round(entry.approximateSize / 1048576)} MiB` : "";

      row.append(badge, label, size);
      row.addEventListener("click", (event) => {
        if (!event.isTrusted) return;
        selectedOptionId = entry.id;
        renderMediaOptions();
      });
      return row;
    }));

    qualityList.hidden = visible.length === 0;
    enqueueBtn.hidden = visible.length === 0;
    enqueueBtn.textContent = ui.strings.btnDownload;
    enqueueBtn.disabled = !selectedOptionId;
  }

  function renderPlaylistOptions() {
    if (!currentPlaylist) return;
    tabs.hidden = true;
    formatRow.hidden = true;
    const presets = [
      { id: "mp4-1080", badge: "FHD", cls: "", label: "MP4 · 1080p", mode: "mp4", maxHeight: 1080 },
      { id: "mp4-720", badge: "HD", cls: "", label: "MP4 · 720p", mode: "mp4", maxHeight: 720 },
      { id: "mp4-best", badge: "MAX", cls: "uhd", label: `MP4 · ${ui.strings.bestQuality}`, mode: "mp4", maxHeight: null },
      { id: "mp3", badge: "MP3", cls: "audio", label: `${ui.strings.labelAudio} · MP3`, mode: "mp3", maxHeight: null },
      { id: "m4a", badge: "M4A", cls: "audio", label: `${ui.strings.labelAudio} · M4A`, mode: "m4a", maxHeight: null },
    ];
    qualityList.replaceChildren(...presets.map((preset) => {
      const row = document.createElement("button");
      row.type = "button";
      row.className = `q-row${preset.id === currentPlaylistMode ? " selected" : ""}`;
      const badge = document.createElement("span");
      badge.className = `q-badge${preset.cls ? ` ${preset.cls}` : ""}`;
      badge.textContent = preset.badge;
      const label = document.createElement("span");
      label.className = "q-label";
      label.textContent = preset.label;
      row.append(badge, label);
      row.addEventListener("click", (event) => {
        if (!event.isTrusted) return;
        currentPlaylistMode = preset.id;
        renderPlaylistOptions();
      });
      return row;
    }));
    qualityList.hidden = false;
    enqueueBtn.hidden = false;
    enqueueBtn.disabled = false;
    enqueueBtn.textContent = ui.strings.playlistDownloadBtn;
  }

  tabVideo.addEventListener("click", (event) => {
    if (!event.isTrusted) return;
    activeMode = "video";
    selectedOptionId = "";
    renderMediaOptions();
  });
  tabAudio.addEventListener("click", (event) => {
    if (!event.isTrusted) return;
    activeMode = "audio";
    selectedOptionId = "";
    renderMediaOptions();
  });
  pillMp4.addEventListener("click", (event) => {
    if (!event.isTrusted) return;
    activeContainer = "mp4";
    selectedOptionId = "";
    renderMediaOptions();
  });
  pillMkv.addEventListener("click", (event) => {
    if (!event.isTrusted) return;
    activeContainer = "mkv";
    selectedOptionId = "";
    renderMediaOptions();
  });

  hidePageBtn.addEventListener("click", (event) => {
    if (!event.isTrusted) return;
    hiddenOnPage = true;
    hidePanel();
    buttonHost.style.display = "none";
  });

  if (youtube) {
    window.addEventListener("yt-navigate-finish", updatePlacement, true);
    window.addEventListener("popstate", updatePlacement);
    new MutationObserver(() => {
      if (mutationTimer) return;
      mutationTimer = setTimeout(() => {
        mutationTimer = 0;
        updatePlacement();
      }, 250);
    }).observe(document.documentElement, {
      childList: true,
      subtree: true,
      attributes: true,
      attributeFilter: ["dark", "is-active"],
    });
    updatePlacement();
  } else {
    document.addEventListener("pointerover", show, true);
    document.addEventListener("focusin", show, true);
    document.addEventListener("play", show, true);
    document.addEventListener("pointerout", (event) => {
      if (event.target === media && panel.hidden) {
        button.classList.remove("active");
      }
    }, true);
    document.addEventListener("loadedmetadata", (event) => {
      if (!media || buttonHost.style.display === "none") show(event);
      else if (event.target === media) updatePlacement();
    }, true);
    showMedia(document.querySelector("video, audio"));
  }

  button.addEventListener("pointerenter", () => {
    const url = mediaUrl(media);
    if (url) schedulePrefetch(url, 0);
  });

  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape" && !panel.hidden) {
      hidePanel();
      button.focus();
    }
  }, true);
  document.addEventListener("pointerdown", (event) => {
    if (panel.hidden) return;
    const path = event.composedPath();
    if (!path.includes(panelHost) && !path.includes(buttonHost)) {
      hidePanel();
    }
  }, true);
  addEventListener("scroll", updatePlacement, { capture: true, passive: true });
  addEventListener("resize", updatePlacement, { passive: true });
  closeBtn.addEventListener("click", (event) => { if (event.isTrusted) hidePanel(); });

  button.addEventListener("click", async (event) => {
    if (!event.isTrusted) return;
    if (!panel.hidden) return hidePanel();
    const ytState = youtubeState();
    let url = mediaUrl(media);
    if (!url && media && /(^|\.)facebook\.com$/i.test(location.hostname)) {
      url = await hydrateFacebookFeedUrl(media);
    }
    if (!url) {
      if (!youtube && media) {
        await syncLanguage();
        if (!panelHost.isConnected) document.documentElement.append(panelHost);
        ++inspection;
        currentMedia = null;
        currentPlaylist = null;
        currentInspectionId = "";
        subtitleEl.hidden = true;
        tabs.hidden = formatRow.hidden = qualityList.hidden = enqueueBtn.hidden = true;
        titleEl.textContent = ui.strings.btnDownloadQualities;
        setStatus(ui.strings.statusOpenVideoPage, { kind: "error" });
        panel.hidden = false;
        button.setAttribute("aria-expanded", "true");
        positionPanel();
      }
      return;
    }
    await syncLanguage();
    if (!panelHost.isConnected) document.documentElement.append(panelHost);

    const generation = ++inspection;
    currentMedia = null;
    currentPlaylist = null;
    currentInspectionId = "";
    selectedOptionId = "";
    subtitleEl.hidden = true;
    tabs.hidden = formatRow.hidden = qualityList.hidden = enqueueBtn.hidden = true;
    enqueueBtn.disabled = false;
    titleEl.textContent = ytState?.mode === "playlist" ? ui.strings.playlistTitle : ui.strings.btnDownloadQualities;
    setStatus(ui.strings.statusInspecting, { loading: true });
    panel.hidden = false;
    button.setAttribute("aria-expanded", "true");
    positionPanel();

    try {
      if (ytState?.mode === "playlist") {
        const info = await request("playlist-inspect", { url });
        if (inspection !== generation) return;
        currentPlaylist = info;
        titleEl.textContent = info.title || ui.strings.playlistTitle;
        subtitleEl.textContent = formatStr(ui.strings.playlistVideosCount, info.entries?.length ?? 0);
        subtitleEl.hidden = false;
        setStatus("", { loading: false });
        renderPlaylistOptions();
        positionPanel();
        return;
      }

      const start = await request("media-inspect", { url });
      if (inspection !== generation) return;
      let result = start;
      let instantHit = start.status === "ready" && Boolean(start.media);

      if (!instantHit) {
        for (let attempt = 0; attempt < 160 && inspection === generation; attempt++) {
          const delay = attempt < 12 ? 250 : attempt < 32 ? 450 : 800;
          await new Promise((resolve) => setTimeout(resolve, delay));
          if (inspection !== generation) return;
          result = await request("media-status", { id: start.id });
          if (inspection !== generation) return;
          if (result.status !== "pending") break;
        }
      }

      if (inspection !== generation) return;
      if (result.status === "pending") {
        setStatus(ui.strings.statusTimedOut, { kind: "error" });
        return;
      }
      if (result.status === "failed" || !result.media) {
        throw new Error(result.error || ui.strings.statusTimedOut);
      }

      currentInspectionId = start.id;
      currentMedia = result.media;
      titleEl.textContent = result.media.title || ui.strings.btnDownloadQualities;
      if (instantHit) {
        subtitleEl.textContent = `⚡ ${ui.strings.prefetchedReady}`;
        subtitleEl.hidden = false;
      }

      const pref = ui.preferredQuality || "";
      if (pref === "mp3" || pref === "m4a") {
        activeMode = "audio";
      } else if (pref.startsWith("mkv")) {
        activeMode = "video";
        activeContainer = "mkv";
      } else {
        activeMode = "video";
        activeContainer = "mp4";
      }
      selectedOptionId = "";
      setStatus("", { loading: false });
      renderMediaOptions();
      positionPanel();
    } catch (error) {
      if (inspection === generation) {
        setStatus(error.message, { kind: "error" });
      }
    }
  });

  enqueueBtn.addEventListener("click", async (event) => {
    if (!event.isTrusted || enqueueBtn.disabled) return;
    const generation = inspection;
    enqueueBtn.disabled = true;
    try {
      if (currentPlaylist) {
        const modeMap = {
          "mp4-1080": { mode: "mp4", maxHeight: 1080 },
          "mp4-720": { mode: "mp4", maxHeight: 720 },
          "mp4-best": { mode: "mp4", maxHeight: null },
          mp3: { mode: "mp3", maxHeight: null },
          m4a: { mode: "m4a", maxHeight: null },
        };
        const chosen = modeMap[currentPlaylistMode] ?? modeMap["mp4-1080"];
        const res = await request("playlist-download", {
          items: currentPlaylist.entries,
          mode: chosen.mode,
          maxHeight: chosen.maxHeight,
        });
        if (inspection !== generation) return;
        tabs.hidden = formatRow.hidden = qualityList.hidden = enqueueBtn.hidden = true;
        setStatus(formatStr(ui.strings.playlistAdded, res.added ?? currentPlaylist.entries.length), { kind: "ok" });
        positionPanel();
        return;
      }

      if (!currentInspectionId || !selectedOptionId) return;
      const prefToSave = selectedOptionId;
      ui.preferredQuality = prefToSave;
      void request("save-preferred-quality", { value: prefToSave }).catch(() => {});

      const job = await request("media-download", { id: currentInspectionId, optionId: selectedOptionId });
      if (inspection !== generation) return;
      tabs.hidden = formatRow.hidden = qualityList.hidden = enqueueBtn.hidden = true;
      setStatus(
        job.status === "awaiting_confirmation"
          ? ui.strings.statusConfirmDesktop
          : ui.strings.statusMediaAdded,
        { kind: "ok" }
      );
      positionPanel();
    } catch (error) {
      if (inspection === generation) {
        setStatus(error.message, { kind: "error" });
      }
    } finally {
      if (inspection === generation) enqueueBtn.disabled = false;
    }
  });
})();
