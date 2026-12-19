import { DEFAULT_LANGUAGE, t } from "./i18n.js";

export const defaults = {
  token: "",
  port: 47831,
  connections: 16,
  autoCapture: false,
  minCaptureSizeMB: 1,
  excludedDomains: "",
  capturePausedUntil: 0,
  prefetchMedia: true,
  preferredQuality: "",
  language: DEFAULT_LANGUAGE,
};

export function settings() {
  return chrome.storage.local.get(defaults);
}

export function httpUrl(value) {
  try {
    const url = new URL(value);
    return ["http:", "https:"].includes(url.protocol) && !url.username && !url.password
      ? url.href
      : null;
  } catch {
    return null;
  }
}

export function isDomainExcluded(urlString, excludedDomains) {
  if (!urlString || !excludedDomains) return false;
  let host;
  try {
    host = new URL(urlString).hostname.toLowerCase().replace(/\.+$/, "");
  } catch {
    return false;
  }
  if (!host) return false;
  const entries = String(excludedDomains)
    .split(/[\s,;]+/)
    .map((item) => item.trim().toLowerCase().replace(/^\*?\./, "").replace(/\.+$/, ""))
    .filter(Boolean);
  for (const domain of entries) {
    if (host === domain || host.endsWith(`.${domain}`)) return true;
  }
  return false;
}

function defaultTimeoutFor(path, method) {
  if (path === "/health") return 3500;
  if (path === "/media/playlist") return 45000;
  if (method === "POST" && (path === "/downloads" || path === "/media/downloads" || path === "/media/batch")) {
    return 15000;
  }
  return 8000;
}

export async function callBridge(config, path, body, { timeoutMs } = {}) {
  const lang = config.language ?? DEFAULT_LANGUAGE;
  if (!/^[a-f0-9]{64}$/i.test(config.token)) {
    throw new Error(t(lang, "missingToken"));
  }
  const method = body === undefined ? "GET" : "POST";
  const timeout = timeoutMs ?? defaultTimeoutFor(path, method);
  let response;
  try {
    response = await fetch(`http://127.0.0.1:${config.port}/v1${path}`, {
      method,
      headers: {
        Authorization: `Bearer ${config.token}`,
        ...(body === undefined ? {} : { "Content-Type": "application/json" }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      cache: "no-store",
      credentials: "omit",
      redirect: "error",
      signal: AbortSignal.timeout(timeout),
    });
  } catch {
    throw new Error(t(lang, "bridgeUnreachable"));
  }
  if (response.status === 401) throw new Error(t(lang, "tokenMismatch"));
  if (!response.ok) {
    const result = await response.json().catch(() => ({}));
    throw new Error(result.error ?? `HTTP ${response.status}`);
  }
  return response.json();
}
