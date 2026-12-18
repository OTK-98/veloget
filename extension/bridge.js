import { DEFAULT_LANGUAGE, t } from "./i18n.js";

export const defaults = {
  token: "",
  port: 47831,
  connections: 16,
  autoCapture: false,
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

export async function callBridge(config, path, body) {
  const lang = config.language ?? DEFAULT_LANGUAGE;
  if (!/^[a-f0-9]{64}$/i.test(config.token)) {
    throw new Error(t(lang, "missingToken"));
  }
  let response;
  try {
    response = await fetch(`http://127.0.0.1:${config.port}/v1${path}`, {
      method: body === undefined ? "GET" : "POST",
      headers: {
        Authorization: `Bearer ${config.token}`,
        ...(body === undefined ? {} : { "Content-Type": "application/json" }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      cache: "no-store",
      credentials: "omit",
      redirect: "error",
      signal: AbortSignal.timeout(6000),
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
