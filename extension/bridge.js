import { DEFAULT_LANGUAGE, t } from "./i18n.js";

export const NATIVE_HOST_NAME = "com.veloget.bridge";

export const defaults = {
  token: "",
  port: 47831,
  connections: 16,
  autoCapture: true,
  minCaptureSizeMB: 1,
  excludedDomains: "",
  capturePausedUntil: 0,
  prefetchMedia: true,
  preferredQuality: "",
  language: DEFAULT_LANGUAGE,
};

let pairingPromise = null;
let lastPairAttemptMs = 0;

export function settings() {
  return chrome.storage.local.get(defaults);
}

export async function pairWithNativeHost({ ensureBridge = true, force = false } = {}) {
  const now = Date.now();
  if (pairingPromise) return pairingPromise;
  if (!force && now - lastPairAttemptMs < 4000) return null;
  if (!chrome.runtime?.sendNativeMessage) return null;

  lastPairAttemptMs = now;
  pairingPromise = new Promise((resolve) => {
    try {
      chrome.runtime.sendNativeMessage(
        NATIVE_HOST_NAME,
        { type: "get-config", ensureBridge: Boolean(ensureBridge) },
        (response) => {
          if (chrome.runtime.lastError || !response?.ok) {
            resolve(null);
            return;
          }
          const rawToken = typeof response.token === "string" ? response.token.trim().toUpperCase() : "";
          const rawPort = Number(response.port);
          if (!/^[A-F0-9]{64}$/.test(rawToken) || !Number.isInteger(rawPort) || rawPort < 1024 || rawPort > 65535) {
            resolve(null);
            return;
          }
          void chrome.storage.local.set({ token: rawToken, port: rawPort })
            .then(() => settings())
            .then((merged) => resolve({ ...merged, token: rawToken, port: rawPort }))
            .catch(() => resolve(null));
        },
      );
    } catch {
      resolve(null);
    }
  }).finally(() => {
    pairingPromise = null;
  });

  return pairingPromise;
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

export async function callBridge(config, path, body, { timeoutMs, allowAutoPair = true } = {}) {
  const lang = config.language ?? DEFAULT_LANGUAGE;
  if (!/^[a-f0-9]{64}$/i.test(config.token)) {
    if (allowAutoPair) {
      const paired = await pairWithNativeHost({ ensureBridge: true });
      if (paired) {
        return callBridge(paired, path, body, { timeoutMs, allowAutoPair: false });
      }
    }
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
    if (allowAutoPair) {
      const paired = await pairWithNativeHost({ ensureBridge: true, force: true });
      if (paired) {
        return callBridge(paired, path, body, { timeoutMs, allowAutoPair: false });
      }
    }
    throw new Error(t(lang, "bridgeUnreachable"));
  }
  if (response.status === 401) {
    if (allowAutoPair) {
      const paired = await pairWithNativeHost({ ensureBridge: true, force: true });
      if (paired) {
        return callBridge(paired, path, body, { timeoutMs, allowAutoPair: false });
      }
    }
    throw new Error(t(lang, "tokenMismatch"));
  }
  if (!response.ok) {
    const result = await response.json().catch(() => ({}));
    throw new Error(result.error ?? `HTTP ${response.status}`);
  }
  return response.json();
}
