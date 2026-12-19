import { callBridge, httpUrl, isDomainExcluded, pairWithNativeHost, settings } from "./bridge.js";
import { DEFAULT_LANGUAGE, getContentStrings, isRtl, t } from "./i18n.js";

const MENU_ID = "veloget-download-link";
const BADGE_ALARM = "veloget-badge";
const ID_PATTERN = /^[a-f0-9-]{36}$/i;
const QUALITY_PATTERN = /^(mp4|mkv|mp3|m4a)(-\d{2,5})?$/;
const ACTIVE_STATUSES = new Set(["downloading", "queued", "awaiting_confirmation"]);

void chrome.storage.local.setAccessLevel({ accessLevel: "TRUSTED_CONTEXTS" });

async function setupContextMenu() {
  const config = await settings();
  const lang = config.language ?? DEFAULT_LANGUAGE;
  await chrome.contextMenus.removeAll().catch(() => {});
  chrome.contextMenus.create({
    id: MENU_ID,
    title: t(lang, "ctxDownloadWith"),
    contexts: ["link", "video", "audio"],
  }, () => {
    void chrome.runtime.lastError;
  });
}

function ensureBadgeAlarm() {
  chrome.alarms.create(BADGE_ALARM, { periodInMinutes: 1 });
}

async function refreshBadge() {
  const config = await settings();
  if (!/^[a-f0-9]{64}$/i.test(config.token)) {
    await chrome.action.setBadgeText({ text: "" });
    return;
  }
  try {
    const jobs = await callBridge(config, "/downloads", undefined, { timeoutMs: 4000 });
    if (config.capturePausedUntil > Date.now()) {
      await chrome.action.setBadgeBackgroundColor({ color: "#D97706" });
      await chrome.action.setBadgeText({ text: "II" });
      return;
    }
    const active = Array.isArray(jobs)
      ? jobs.filter((job) => ACTIVE_STATUSES.has(job.status)).length
      : 0;
    if (active > 0) {
      await chrome.action.setBadgeBackgroundColor({ color: "#10B981" });
      await chrome.action.setBadgeText({ text: String(active) });
    } else {
      await chrome.action.setBadgeText({ text: "" });
    }
  } catch {
    await chrome.action.setBadgeBackgroundColor({ color: "#E11D48" });
    await chrome.action.setBadgeText({ text: "!" });
  }
}

async function broadcastLanguage(lang) {
  const payload = {
    type: "i18n-updated",
    lang,
    dir: isRtl(lang) ? "rtl" : "ltr",
    strings: getContentStrings(lang),
  };
  const tabs = await chrome.tabs.query({}).catch(() => []);
  for (const tab of tabs) {
    if (!tab.id || tab.incognito) continue;
    void chrome.tabs.sendMessage(tab.id, payload).catch(() => {});
  }
}

chrome.runtime.onInstalled.addListener(() => {
  ensureBadgeAlarm();
  void setupContextMenu();
  void pairWithNativeHost({ ensureBridge: true }).finally(() => refreshBadge());
});

chrome.runtime.onStartup.addListener(() => {
  ensureBadgeAlarm();
  void setupContextMenu();
  void pairWithNativeHost({ ensureBridge: true }).finally(() => refreshBadge());
});

chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === BADGE_ALARM) void refreshBadge();
});

chrome.storage.onChanged.addListener((changes, areaName) => {
  if (areaName !== "local") return;
  if (changes.language) {
    const nextLang = changes.language.newValue ?? DEFAULT_LANGUAGE;
    void setupContextMenu();
    void broadcastLanguage(nextLang);
  }
  if (changes.token || changes.port || changes.capturePausedUntil || changes.autoCapture) {
    void refreshBadge();
  }
});

chrome.contextMenus.onClicked.addListener((info) => {
  if (info.menuItemId !== MENU_ID) return;
  const targetUrl = httpUrl(info.linkUrl || info.srcUrl);
  if (!targetUrl) return;
  void settings()
    .then(async (config) => {
      await callBridge(config, "/downloads", {
        url: targetUrl,
        connections: config.connections,
        fromBrowser: true,
      }, { timeoutMs: 15000 });
      await refreshBadge();
    })
    .catch((error) => console.warn("Context menu download failed:", error.message));
});

chrome.downloads.onCreated.addListener((item) => {
  void handoff(item).catch((error) => console.warn("Download handoff failed:", error.message));
});

async function handoff(item) {
  if (item.incognito || item.byExtensionId || item.danger !== "safe" || item.state !== "in_progress") return;
  const url = httpUrl(item.finalUrl || item.url);
  if (!url) return;
  const config = await settings();
  if (!config.autoCapture || !config.token) return;
  if (config.capturePausedUntil > Date.now()) return;

  const minBytes = Math.max(0, Number(config.minCaptureSizeMB) || 0) * 1024 * 1024;
  if (minBytes > 0 && item.totalBytes > 0 && item.totalBytes < minBytes) return;
  if (isDomainExcluded(url, config.excludedDomains) ||
      (item.referrer && isDomainExcluded(item.referrer, config.excludedDomains))) {
    return;
  }

  await chrome.downloads.pause(item.id);
  try {
    const [current] = await chrome.downloads.search({ id: item.id });
    if (current?.state !== "in_progress" || !current.paused) return;
    if (current.danger !== "safe") {
      await chrome.downloads.resume(item.id);
      return;
    }
    const resolvedUrl = httpUrl(current.finalUrl || current.url);
    if (!resolvedUrl ||
        (minBytes > 0 && current.totalBytes > 0 && current.totalBytes < minBytes) ||
        isDomainExcluded(resolvedUrl, config.excludedDomains) ||
        (current.referrer && isDomainExcluded(current.referrer, config.excludedDomains))) {
      await chrome.downloads.resume(item.id);
      return;
    }
    const fileName = current.filename?.split(/[\\/]/).pop() || undefined;
    await callBridge(config, "/downloads", {
      url: resolvedUrl,
      fileName,
      connections: config.connections,
      verifyBrowserDownload: true,
      expectedMime: current.mime?.split(";")[0].trim() || undefined,
      expectedSize: current.totalBytes >= 0 ? current.totalBytes : undefined,
      fromBrowser: true,
    }, { timeoutMs: 15000 });
    await chrome.downloads.cancel(item.id);
    void refreshBadge();
  } catch (error) {
    await chrome.downloads.resume(item.id).catch(() => {});
    throw error;
  }
}

const CONTENT_MESSAGE_TYPES = new Set([
  "get-i18n",
  "media-prefetch",
  "media-inspect",
  "media-status",
  "media-download",
  "playlist-inspect",
  "playlist-download",
  "save-preferred-quality",
  "refresh-badge",
]);

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id || sender.tab?.incognito) return;
  const type = message?.type;
  if (type === "auto-pair") {
    void pairWithNativeHost({ ensureBridge: true, force: true })
      .then((paired) => reply({ ok: Boolean(paired), config: paired }))
      .catch(() => reply({ ok: false, config: null }));
    return true;
  }
  if (type === "refresh-badge") {
    void refreshBadge()
      .then(() => reply({ ok: true }))
      .catch(() => reply({ ok: false }));
    return true;
  }
  if (!sender.tab || !CONTENT_MESSAGE_TYPES.has(type)) return;

  if (type === "get-i18n") {
    void settings()
      .then((config) => {
        const lang = config.language ?? DEFAULT_LANGUAGE;
        reply({
          lang,
          dir: isRtl(lang) ? "rtl" : "ltr",
          strings: getContentStrings(lang),
          prefetchMedia: config.prefetchMedia !== false,
          preferredQuality: config.preferredQuality || "",
        });
      })
      .catch((error) => reply({ error: error.message }));
    return true;
  }

  if (type === "save-preferred-quality") {
    const value = typeof message.value === "string" && QUALITY_PATTERN.test(message.value)
      ? message.value
      : "";
    void chrome.storage.local.set({ preferredQuality: value })
      .then(() => reply({ ok: true, value }))
      .catch((error) => reply({ error: error.message }));
    return true;
  }

  void settings()
    .then(async (config) => {
      const lang = config.language ?? DEFAULT_LANGUAGE;

      if (type === "media-prefetch") {
        if (!/^[a-f0-9]{64}$/i.test(config.token) || config.prefetchMedia === false) {
          return { skipped: true };
        }
        const url = httpUrl(message.url);
        if (!url) return { skipped: true };
        try {
          return await callBridge(config, "/media/inspect", { url, prefetch: true }, { timeoutMs: 5000 });
        } catch {
          return { skipped: true };
        }
      }

      if (type === "media-inspect") {
        const url = httpUrl(message.url);
        if (!url) throw new Error(t(lang, "noMediaUrl"));
        return callBridge(config, "/media/inspect", { url, prefetch: false }, { timeoutMs: 8000 });
      }

      if (type === "media-status") {
        if (!ID_PATTERN.test(message.id)) throw new Error(t(lang, "invalidInspectId"));
        return callBridge(config, `/media/inspect/${message.id}`, undefined, { timeoutMs: 6000 });
      }

      if (type === "media-download") {
        if (!ID_PATTERN.test(message.id)) throw new Error(t(lang, "invalidInspectId"));
        const result = await callBridge(config, "/media/downloads", {
          inspectionId: message.id,
          optionId: message.optionId,
          fromBrowser: true,
        }, { timeoutMs: 15000 });
        void refreshBadge();
        return result;
      }

      if (type === "playlist-inspect") {
        const url = httpUrl(message.url);
        if (!url) throw new Error(t(lang, "noMediaUrl"));
        return callBridge(config, "/media/playlist", { url }, { timeoutMs: 45000 });
      }

      if (type === "playlist-download") {
        const items = Array.isArray(message.items)
          ? message.items
              .map((entry) => ({ url: httpUrl(entry?.url), title: typeof entry?.title === "string" ? entry.title : undefined }))
              .filter((entry) => entry.url)
          : [];
        if (items.length === 0) throw new Error(t(lang, "noMediaUrl"));
        const mode = typeof message.mode === "string" ? message.mode : "mp4";
        const maxHeight = Number.isFinite(message.maxHeight) ? message.maxHeight : null;
        const result = await callBridge(config, "/media/batch", { items, mode, maxHeight }, { timeoutMs: 15000 });
        void refreshBadge();
        return result;
      }

      throw new Error("Unsupported action.");
    })
    .then(reply)
    .catch((error) => reply({ error: error.message }));
  return true;
});
