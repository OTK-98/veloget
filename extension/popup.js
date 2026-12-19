import { callBridge, httpUrl, pairWithNativeHost, settings } from "./bridge.js";
import { DEFAULT_LANGUAGE, LANGUAGES, isRtl, t } from "./i18n.js";

const ACTIVE_STATUSES = new Set(["downloading", "queued", "awaiting_confirmation", "scheduled"]);

const configForm = document.querySelector("#config");
const downloadForm = document.querySelector("#download");
const statusBanner = document.querySelector("#status");
const languageSelect = document.querySelector("#language");
const connPill = document.querySelector("#connPill");
const connLabel = document.querySelector("#connLabel");
const settingsPanel = document.querySelector("#settingsPanel");
const token = document.querySelector("#token");
const toggleTokenBtn = document.querySelector("#toggleToken");
const connections = document.querySelector("#connections");
const port = document.querySelector("#port");
const autoCapture = document.querySelector("#autoCapture");
const prefetchMedia = document.querySelector("#prefetchMedia");
const minCaptureSizeMB = document.querySelector("#minCaptureSizeMB");
const excludedDomains = document.querySelector("#excludedDomains");
const pauseToggle = document.querySelector("#pauseToggle");
const pauseInfo = document.querySelector("#pauseInfo");
const recentList = document.querySelector("#recentList");
const recentEmpty = document.querySelector("#recentEmpty");
const urlInput = document.querySelector("#url");

let currentLang = DEFAULT_LANGUAGE;
let currentPausedUntil = 0;
let pollTimer = 0;
let lastConnectionState = "warn";
let lastJobs = [];

for (const lang of LANGUAGES) {
  languageSelect.add(new Option(lang.name, lang.code));
}

function setBanner(text, kind = "") {
  statusBanner.hidden = !text;
  statusBanner.className = `status-banner${kind ? ` ${kind}` : ""}`;
  statusBanner.textContent = text;
}

function setConnection(state) {
  lastConnectionState = state;
  connPill.className = `conn-pill ${state}`;
  const key = state === "online" ? "statusConnected" : state === "offline" ? "statusOffline" : "statusSetupNeeded";
  connLabel.textContent = t(currentLang, key);
}

function updatePauseUi() {
  const paused = currentPausedUntil > Date.now();
  pauseToggle.hidden = !autoCapture.checked && !paused;
  pauseToggle.classList.toggle("paused", paused);
  pauseToggle.textContent = paused ? t(currentLang, "resumeCapture") : t(currentLang, "pauseCapture10m");
  if (paused) {
    const mins = Math.max(1, Math.ceil((currentPausedUntil - Date.now()) / 60000));
    pauseInfo.textContent = `${t(currentLang, "statusCapturePaused")} · ${t(currentLang, "pausedRemaining", mins)}`;
    pauseInfo.hidden = false;
  } else {
    pauseInfo.hidden = true;
  }
}

function applyLanguage(lang) {
  currentLang = LANGUAGES.some((item) => item.code === lang) ? lang : DEFAULT_LANGUAGE;
  document.documentElement.lang = currentLang;
  document.documentElement.dir = isRtl(currentLang) ? "rtl" : "ltr";
  document.title = t(currentLang, "appTitle");
  languageSelect.setAttribute("aria-label", t(currentLang, "languageLabel"));
  excludedDomains.placeholder = t(currentLang, "excludedDomainsPlaceholder");
  for (const el of document.querySelectorAll("[data-i18n]")) {
    el.textContent = t(currentLang, el.dataset.i18n);
  }
  toggleTokenBtn.textContent = t(currentLang, token.type === "text" ? "hideToken" : "showToken");
  setConnection(lastConnectionState);
  updatePauseUi();
  renderRecent(lastJobs);
}

function humanSize(bytes) {
  if (!Number.isFinite(bytes) || bytes < 0) return "—";
  if (bytes < 1024) return `${bytes} B`;
  const units = ["KiB", "MiB", "GiB"];
  let value = bytes / 1024;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${value.toFixed(value >= 100 ? 0 : 1)} ${units[unit]}`;
}

function humanSpeed(bytesPerSec) {
  if (!Number.isFinite(bytesPerSec) || bytesPerSec <= 0) return "";
  return `${humanSize(bytesPerSec)}/s`;
}

function renderRecent(jobs) {
  lastJobs = Array.isArray(jobs) ? jobs : [];
  if (lastJobs.length === 0) {
    recentEmpty.hidden = false;
    recentList.replaceChildren(recentEmpty);
    return;
  }
  recentEmpty.hidden = true;
  const active = lastJobs.filter((job) => ACTIVE_STATUSES.has(job.status));
  const others = lastJobs.filter((job) => !ACTIVE_STATUSES.has(job.status));
  const ordered = [...active, ...others].slice(0, 4);

  const nodes = ordered.map((job) => {
    const row = document.createElement("div");
    row.className = "job-row";

    const top = document.createElement("div");
    top.className = "job-top";
    const name = document.createElement("span");
    name.className = "job-name";
    name.textContent = job.fileName || job.url;
    name.title = job.fileName || job.url;
    top.append(name);

    if (job.status === "downloading" || job.status === "paused") {
      const actionBtn = document.createElement("button");
      actionBtn.type = "button";
      actionBtn.className = "job-action";
      const isDownloading = job.status === "downloading";
      actionBtn.textContent = t(currentLang, isDownloading ? "pauseJob" : "resumeJob");
      actionBtn.addEventListener("click", async () => {
        actionBtn.disabled = true;
        try {
          const cfg = await settings();
          await callBridge(cfg, `/downloads/${job.id}/${isDownloading ? "pause" : "resume"}`, {});
          await refreshStatus(false);
        } catch (error) {
          setBanner(error.message, "error");
        } finally {
          actionBtn.disabled = false;
        }
      });
      top.append(actionBtn);
    }

    const percent = job.size > 0
      ? Math.min(100, Math.round((job.receivedBytes / job.size) * 100))
      : job.status === "completed" ? 100 : 0;

    const track = document.createElement("div");
    track.className = "progress-track";
    const fill = document.createElement("div");
    fill.className = "progress-fill";
    fill.style.width = `${percent}%`;
    track.append(fill);

    const meta = document.createElement("div");
    meta.className = "job-meta";
    const left = document.createElement("span");
    left.textContent = job.status === "completed"
      ? `100% · ${humanSize(job.size)}`
      : `${percent}% · ${job.status.replace(/_/g, " ")}`;
    const right = document.createElement("span");
    right.textContent = job.status === "downloading" ? humanSpeed(job.bytesPerSecond) : "";
    meta.append(left, right);

    row.append(top, track, meta);
    return row;
  });

  recentList.replaceChildren(...nodes);
}

function schedulePolling(jobs) {
  clearTimeout(pollTimer);
  const hasActive = Array.isArray(jobs) && jobs.some((job) => ACTIVE_STATUSES.has(job.status));
  if (hasActive) {
    pollTimer = setTimeout(() => { void refreshStatus(false); }, 1500);
  }
}

async function refreshStatus(adjustPanel = true) {
  let cfg = await settings();
  currentPausedUntil = Number(cfg.capturePausedUntil) || 0;
  updatePauseUi();

  if (!/^[a-f0-9]{64}$/i.test(cfg.token)) {
    const paired = await pairWithNativeHost({ ensureBridge: true, force: true });
    if (paired) {
      cfg = paired;
      token.value = paired.token;
      port.value = paired.port;
    } else {
      setConnection("warn");
      if (adjustPanel) settingsPanel.open = true;
      renderRecent([]);
      setBanner(t(currentLang, "openSettingsHint"));
      return false;
    }
  }

  try {
    const jobs = await callBridge(cfg, "/downloads", undefined, { timeoutMs: 3500 });
    setConnection("online");
    if (adjustPanel) settingsPanel.open = false;
    renderRecent(jobs);
    schedulePolling(jobs);
    if (statusBanner.textContent === t(currentLang, "openSettingsHint")) {
      setBanner("");
    }
    void chrome.runtime.sendMessage({ type: "refresh-badge" }).catch(() => {});
    return true;
  } catch (error) {
    const paired = await pairWithNativeHost({ ensureBridge: true, force: true });
    if (paired) {
      token.value = paired.token;
      port.value = paired.port;
      try {
        const jobs = await callBridge(paired, "/downloads", undefined, { timeoutMs: 4500, allowAutoPair: false });
        setConnection("online");
        if (adjustPanel) settingsPanel.open = false;
        renderRecent(jobs);
        schedulePolling(jobs);
        if (statusBanner.textContent === t(currentLang, "openSettingsHint")) {
          setBanner("");
        }
        void chrome.runtime.sendMessage({ type: "refresh-badge" }).catch(() => {});
        return true;
      } catch (retryError) {
        setConnection("offline");
        if (adjustPanel) settingsPanel.open = true;
        setBanner(retryError.message, "error");
        return false;
      }
    }
    setConnection("offline");
    if (adjustPanel) settingsPanel.open = true;
    setBanner(error.message, "error");
    return false;
  }
}

try {
  const config = await settings();
  applyLanguage(config.language);
  languageSelect.value = currentLang;
  token.value = config.token;
  connections.value = config.connections;
  port.value = config.port;
  autoCapture.checked = config.autoCapture;
  prefetchMedia.checked = config.prefetchMedia !== false;
  minCaptureSizeMB.value = config.minCaptureSizeMB ?? 1;
  excludedDomains.value = config.excludedDomains ?? "";
  currentPausedUntil = Number(config.capturePausedUntil) || 0;
  updatePauseUi();
  await refreshStatus(true);
} catch (error) {
  applyLanguage(DEFAULT_LANGUAGE);
  setBanner(error.message, "error");
}

languageSelect.addEventListener("change", async () => {
  applyLanguage(languageSelect.value);
  await chrome.storage.local.set({ language: currentLang });
});

toggleTokenBtn.addEventListener("click", () => {
  token.type = token.type === "password" ? "text" : "password";
  toggleTokenBtn.textContent = t(currentLang, token.type === "text" ? "hideToken" : "showToken");
});

autoCapture.addEventListener("change", async () => {
  await chrome.storage.local.set({ autoCapture: autoCapture.checked });
  updatePauseUi();
});

prefetchMedia.addEventListener("change", async () => {
  await chrome.storage.local.set({ prefetchMedia: prefetchMedia.checked });
});

pauseToggle.addEventListener("click", async () => {
  const paused = currentPausedUntil > Date.now();
  currentPausedUntil = paused ? 0 : Date.now() + 10 * 60 * 1000;
  await chrome.storage.local.set({ capturePausedUntil: currentPausedUntil });
  updatePauseUi();
});

configForm.addEventListener("submit", (event) => {
  event.preventDefault();
  void perform(configForm, async () => {
    const config = {
      token: token.value.trim().toUpperCase(),
      connections: connections.valueAsNumber,
      port: port.valueAsNumber,
      autoCapture: autoCapture.checked,
      prefetchMedia: prefetchMedia.checked,
      minCaptureSizeMB: Math.max(0, Number(minCaptureSizeMB.value) || 0),
      excludedDomains: excludedDomains.value.trim(),
      language: currentLang,
    };
    await callBridge(config, "/health");
    await chrome.storage.local.set(config);
    settingsPanel.open = false;
    await refreshStatus(false);
    return t(currentLang, "settingsSaved");
  });
});

downloadForm.addEventListener("submit", (event) => {
  event.preventDefault();
  void perform(downloadForm, async () => {
    const directUrl = httpUrl(urlInput.value);
    if (!directUrl) throw new Error(t(currentLang, "invalidUrl"));
    const config = await settings();
    const job = await callBridge(config, "/downloads", {
      url: directUrl,
      connections: config.connections,
      fromBrowser: true,
    });
    urlInput.value = "";
    await refreshStatus(false);
    if (job.status === "awaiting_confirmation") return t(currentLang, "confirmInDesktop");
    return t(currentLang, "addedToQueue", job.id);
  });
});

async function perform(form, action) {
  const button = form.querySelector('button[type="submit"]');
  button.disabled = true;
  setBanner(t(currentLang, "connecting"));
  try {
    setBanner(await action(), "ok");
  } catch (error) {
    setBanner(error.message, "error");
  } finally {
    button.disabled = false;
  }
}

addEventListener("unload", () => clearTimeout(pollTimer));
