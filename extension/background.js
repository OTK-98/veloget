import { callBridge, httpUrl, settings } from "./bridge.js";
import { DEFAULT_LANGUAGE, getContentStrings, isRtl, t } from "./i18n.js";

void chrome.storage.local.setAccessLevel({ accessLevel: "TRUSTED_CONTEXTS" });

chrome.downloads.onCreated.addListener((item) => {
  void handoff(item).catch((error) => console.warn("Download handoff failed:", error.message));
});

async function handoff(item) {
  if (item.incognito || item.byExtensionId || item.danger !== "safe" || item.state !== "in_progress") return;
  const url = httpUrl(item.finalUrl || item.url);
  if (!url) return;
  const config = await settings();
  if (!config.autoCapture || !config.token) return;

  await chrome.downloads.pause(item.id);
  try {
    const [current] = await chrome.downloads.search({ id: item.id });
    if (current?.state !== "in_progress" || !current.paused) return;
    if (current.danger !== "safe") {
      await chrome.downloads.resume(item.id);
      return;
    }
    const resolvedUrl = httpUrl(current.finalUrl || current.url);
    if (!resolvedUrl) {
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
    });
    await chrome.downloads.cancel(item.id);
  } catch (error) {
    await chrome.downloads.resume(item.id).catch(() => {});
    throw error;
  }
}

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id || !sender.tab || sender.tab.incognito) return;
  const type = message?.type;
  if (type === "get-i18n") {
    void settings()
      .then((config) => {
        const lang = config.language ?? DEFAULT_LANGUAGE;
        reply({ lang, dir: isRtl(lang) ? "rtl" : "ltr", strings: getContentStrings(lang) });
      })
      .catch((error) => reply({ error: error.message }));
    return true;
  }
  const idPattern = /^[a-f0-9-]{36}$/i;
  if (!["media-inspect", "media-status", "media-download"].includes(type)) return;
  void settings()
    .then((config) => {
      const lang = config.language ?? DEFAULT_LANGUAGE;
      if (type === "media-inspect") {
        const url = httpUrl(message.url);
        if (!url) throw new Error(t(lang, "noMediaUrl"));
        return callBridge(config, "/media/inspect", { url });
      }
      if (!idPattern.test(message.id)) throw new Error(t(lang, "invalidInspectId"));
      if (type === "media-status") return callBridge(config, `/media/inspect/${message.id}`);
      return callBridge(config, "/media/downloads", {
        inspectionId: message.id, optionId: message.optionId, fromBrowser: true,
      });
    })
    .then(reply)
    .catch((error) => reply({ error: error.message }));
  return true;
});
