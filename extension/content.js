(() => {
  const directMedia = /\.(mp4|m4v|webm|mov|mkv|mp3|m4a|aac|ogg|ogv|wav|flac|m3u8|mpd)$/i;
  const youtube = /(^|\.)(youtube\.com|youtube-nocookie\.com)$/i.test(location.hostname);
  const minimumVideoWidth = 300;
  let media;
  let anchor;
  let youtubeVideoId;
  let placementScheduled = false;
  let inspection = 0;

  let ui = {
    lang: "en",
    dir: "ltr",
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
    },
  };

  // Button host (inline inside YouTube's action bar, or fixed over non-YouTube players)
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
      border: 1px solid rgba(150, 227, 198, 0.35);
      background: rgba(255, 255, 255, 0.1);
      color: #96e3c6;
      cursor: pointer;
      transition: background-color .15s ease, border-color .15s ease, transform .1s ease;
    }
    button.light {
      border-color: rgba(15, 109, 85, 0.28);
      background: rgba(0, 0, 0, 0.06);
      color: #0f6d55;
    }
    button.floating {
      background: rgba(16, 27, 43, 0.9);
      border-color: #627b9c;
      color: #96e3c6;
      box-shadow: 0 2px 10px rgba(0, 0, 0, 0.45);
    }
    button:hover {
      background: rgba(150, 227, 198, 0.22);
      border-color: #96e3c6;
    }
    button.light:hover {
      background: rgba(15, 109, 85, 0.14);
      border-color: #0f6d55;
    }
    button:active { transform: scale(0.95); }
    button:focus-visible { outline: 2px solid #96e3c6; outline-offset: 2px; }
    svg { width: 18px; height: 18px; display: block; pointer-events: none; }
  `;
  const button = document.createElement("button");
  button.type = "button";
  button.setAttribute("aria-expanded", "false");

  const svgNs = "http://www.w3.org/2000/svg";
  const icon = document.createElementNS(svgNs, "svg");
  icon.setAttribute("viewBox", "0 0 24 24");
  icon.setAttribute("fill", "none");
  icon.setAttribute("stroke", "currentColor");
  icon.setAttribute("stroke-width", "2.1");
  icon.setAttribute("stroke-linecap", "round");
  icon.setAttribute("stroke-linejoin", "round");
  const iconPath = document.createElementNS(svgNs, "path");
  iconPath.setAttribute("d", "M12 3v11m0 0l-4.5-4.5M12 14l4.5-4.5M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2");
  icon.append(iconPath);
  button.append(icon);
  buttonShadow.append(buttonStyle, button);

  // Dropdown panel host (always fixed at documentElement level so nothing clips it)
  const panelHost = document.createElement("div");
  panelHost.style.cssText = "all:initial;position:fixed;z-index:2147483647;display:none";
  const panelShadow = panelHost.attachShadow({ mode: "closed" });
  const panelStyle = document.createElement("style");
  panelStyle.textContent = `
    :host { font: 13px system-ui, sans-serif; }
    [hidden] { display: none !important; }
    section {
      color: #f2f6ff;
      background: #101b2b;
      border: 1px solid #3c5270;
      border-radius: 12px;
      padding: 12px;
      width: min(270px, 82vw);
      box-shadow: 0 10px 28px rgba(0, 0, 0, 0.55);
    }
    p { margin: 0 0 9px; overflow-wrap: anywhere; line-height: 1.35; }
    select, button {
      font: inherit;
      color: #f2f6ff;
      background: #182740;
      border: 1px solid #627b9c;
      border-radius: 8px;
      padding: 8px 10px;
    }
    select { width: 100%; margin-block-end: 9px; }
    .actions { display: flex; gap: 6px; }
    .actions button { flex: 1; cursor: pointer; font-weight: 600; }
    .actions button.primary { background: #1d4a3f; border-color: #58c7a0; color: #ecfff8; }
    .actions button:disabled { opacity: .6; cursor: wait; }
  `;
  const panel = document.createElement("section");
  panel.hidden = true;
  const status = document.createElement("p");
  status.setAttribute("role", "status");
  const options = document.createElement("select");
  const actions = document.createElement("div");
  actions.className = "actions";
  const enqueue = document.createElement("button");
  enqueue.type = "button";
  enqueue.className = "primary";
  const close = document.createElement("button");
  close.type = "button";
  actions.append(enqueue, close);
  panel.append(status, options, actions);
  panelShadow.append(panelStyle, panel);

  const resizeObserver = new ResizeObserver(updatePlacement);

  function applyUi() {
    panel.lang = button.lang = ui.lang;
    panel.dir = button.dir = ui.dir;
    button.title = ui.strings.btnDownloadQualities;
    button.setAttribute("aria-label", ui.strings.btnDownloadQualities);
    options.setAttribute("aria-label", ui.strings.ariaQualityFormat);
    enqueue.textContent = ui.strings.btnDownload;
    close.textContent = ui.strings.btnClose;
  }

  async function syncLanguage() {
    try {
      const response = await chrome.runtime.sendMessage({ type: "get-i18n" });
      if (response && !response.error && response.strings) {
        ui = response;
        applyUi();
      }
    } catch {
      // Keep current strings if background is temporarily unavailable.
    }
  }

  applyUi();
  void syncLanguage();

  function youtubeWatchId() {
    return window === window.top && location.pathname === "/watch"
      ? new URLSearchParams(location.search).get("v")
      : null;
  }

  function mediaUrl(el) {
    if (youtube) return youtubeWatchId() ? location.href : null;
    if (!el) return null;
    if (el.currentSrc) {
      const src = new URL(el.currentSrc);
      if (["http:", "https:"].includes(src.protocol) && directMedia.test(src.pathname)) return src.href;
    }
    return ["http:", "https:"].includes(location.protocol) ? location.href : null;
  }

  function findYouTubeActionBar() {
    const selectors = [
      "ytd-watch-metadata #actions #top-level-buttons-computed",
      "ytd-watch-metadata #actions ytd-menu-renderer #top-level-buttons-computed",
      "#actions-inner #top-level-buttons-computed",
      "#menu-container #top-level-buttons-computed",
    ];
    for (const selector of selectors) {
      const el = document.querySelector(selector);
      if (el && el.getBoundingClientRect().height > 0) return el;
    }
    return null;
  }

  function updateButtonTheme() {
    if (youtube) {
      const isDark = document.documentElement.hasAttribute("dark") ||
        getComputedStyle(document.documentElement).colorScheme?.includes("dark");
      button.classList.remove("floating");
      button.classList.toggle("light", !isDark);
    } else {
      button.classList.remove("light");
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
    const panelWidth = Math.min(296, innerWidth * 0.85);
    const left = Math.max(8, Math.min(ui.dir === "rtl" ? rect.right - panelWidth : rect.left, innerWidth - panelWidth - 8));
    panelHost.style.left = `${left}px`;
    const spaceBelow = innerHeight - rect.bottom;
    if (spaceBelow < 180 && rect.top > spaceBelow) {
      panelHost.style.top = "auto";
      panelHost.style.bottom = `${Math.max(8, innerHeight - rect.top + 8)}px`;
    } else {
      panelHost.style.bottom = "auto";
      panelHost.style.top = `${Math.max(8, rect.bottom + 8)}px`;
    }
    panelHost.style.display = "block";
  }

  function setTarget(player, element) {
    const parent = youtube ? player : document.documentElement;
    if (player === anchor && element === media && (!player || buttonHost.parentElement === parent)) return;
    hidePanel();
    resizeObserver.disconnect();
    anchor = player;
    media = element;
    if (!anchor) {
      buttonHost.remove();
      return;
    }
    resizeObserver.observe(anchor);
    if (media && media !== anchor) resizeObserver.observe(media);
    if (youtube) {
      buttonHost.style.position = "static";
      buttonHost.style.marginInlineStart = "8px";
      buttonHost.style.zIndex = "auto";
      anchor.append(buttonHost);
    } else {
      buttonHost.style.position = "fixed";
      buttonHost.style.marginInlineStart = "0";
      buttonHost.style.zIndex = "2147483647";
      parent.append(buttonHost);
    }
    if (!panelHost.isConnected) document.documentElement.append(panelHost);
  }

  function placeYouTube() {
    const videoId = youtubeWatchId();
    if (videoId !== youtubeVideoId) {
      youtubeVideoId = videoId;
      hidePanel();
    }
    const bar = videoId ? findYouTubeActionBar() : null;
    setTarget(bar, null);
    if (!bar) {
      buttonHost.style.display = "none";
      hidePanel();
      return;
    }
    updateButtonTheme();
    buttonHost.style.display = "inline-flex";
    positionPanel();
  }

  function place() {
    if (youtube) {
      placeYouTube();
      return;
    }
    if (!anchor?.isConnected || !media?.isConnected || !mediaUrl(media)) {
      buttonHost.style.display = "none";
      hidePanel();
      return;
    }
    const rect = anchor.getBoundingClientRect();
    const video = media instanceof HTMLVideoElement;
    const mediaWidth = anchor === media ? rect.width : media.getBoundingClientRect().width;
    if (rect.width < 100 || (video && mediaWidth < minimumVideoWidth) || rect.height < 28 || rect.bottom < 25 || rect.top >= innerHeight ||
        rect.right < 100 || rect.left >= innerWidth - 70) {
      if (!panel.hidden) hidePanel();
      buttonHost.style.display = "none";
      return;
    }
    updateButtonTheme();
    buttonHost.style.left = `${Math.max(8, Math.min(rect.left + 8, innerWidth - 48))}px`;
    buttonHost.style.top = `${Math.max(8, rect.top + 8)}px`;
    buttonHost.style.display = "inline-flex";
    positionPanel();
  }

  function updatePlacement() {
    if ((!youtube && !media) || placementScheduled) return;
    placementScheduled = true;
    requestAnimationFrame(() => {
      placementScheduled = false;
      place();
    });
  }

  function showMedia(target) {
    if (!(target instanceof HTMLMediaElement) || !panel.hidden) return;
    if (target instanceof HTMLVideoElement && target.getBoundingClientRect().width < minimumVideoWidth) return;
    setTarget(target, target);
    place();
  }

  function show(event) {
    const target = event.composedPath()[0];
    showMedia(target instanceof HTMLMediaElement ? target : event.target);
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

  if (youtube) {
    window.addEventListener("yt-navigate-finish", updatePlacement, true);
    window.addEventListener("popstate", updatePlacement);
    new MutationObserver(updatePlacement).observe(document.documentElement, {
      childList: true,
      subtree: true,
      attributes: true,
      attributeFilter: ["dark"],
    });
    updatePlacement();
  } else {
    document.addEventListener("pointerover", show, true);
    document.addEventListener("focusin", show, true);
    document.addEventListener("play", show, true);
    document.addEventListener("loadedmetadata", (event) => {
      if (!media || buttonHost.style.display === "none") show(event);
      else if (event.target === media) updatePlacement();
    }, true);
    showMedia(document.querySelector("video, audio"));
  }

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
  close.addEventListener("click", (event) => { if (event.isTrusted) hidePanel(); });

  button.addEventListener("click", async (event) => {
    if (!event.isTrusted) return;
    if (!panel.hidden) return hidePanel();
    const url = mediaUrl(media);
    if (!url) return;
    await syncLanguage();
    if (!panelHost.isConnected) document.documentElement.append(panelHost);
    const generation = ++inspection;
    panel.hidden = false;
    button.setAttribute("aria-expanded", "true");
    options.hidden = enqueue.hidden = true;
    enqueue.disabled = false;
    status.textContent = ui.strings.statusInspecting;
    positionPanel();
    try {
      const { id } = await request("media-inspect", { url });
      for (let attempt = 0; attempt < 300 && inspection === generation; attempt++) {
        await new Promise((resolve) => setTimeout(resolve, 1200));
        if (inspection !== generation) return;
        const result = await request("media-status", { id });
        if (inspection !== generation) return;
        if (result.status === "pending") continue;
        status.textContent = result.media.title;
        options.replaceChildren(...result.media.options.map((entry) => {
          const size = entry.approximateSize ? ` · ≈ ${Math.round(entry.approximateSize / 1048576)} MiB` : "";
          const quality = entry.height
            ? `${entry.height}p`
            : entry.container === "mp3" || entry.container === "m4a"
              ? ui.strings.labelAudio
              : ui.strings.labelOriginal;
          return new Option(`${entry.container.toUpperCase()} · ${quality}${size}`, entry.id);
        }));
        options.hidden = enqueue.hidden = false;
        options.dataset.inspectionId = id;
        positionPanel();
        options.focus();
        return;
      }
      if (inspection === generation) status.textContent = ui.strings.statusTimedOut;
    } catch (error) {
      if (inspection === generation) status.textContent = error.message;
    }
  });

  enqueue.addEventListener("click", async (event) => {
    if (!event.isTrusted || enqueue.disabled) return;
    const generation = inspection;
    enqueue.disabled = true;
    try {
      const job = await request("media-download", { id: options.dataset.inspectionId, optionId: options.value });
      if (inspection !== generation) return;
      options.hidden = enqueue.hidden = true;
      status.textContent = job.status === "awaiting_confirmation"
        ? ui.strings.statusConfirmDesktop
        : ui.strings.statusMediaAdded;
      positionPanel();
    } catch (error) {
      if (inspection === generation) status.textContent = error.message;
    } finally {
      if (inspection === generation) enqueue.disabled = false;
    }
  });
})();
