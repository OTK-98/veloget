import { callBridge, httpUrl, settings } from "./bridge.js";
import { DEFAULT_LANGUAGE, LANGUAGES, isRtl, t } from "./i18n.js";

const configForm = document.querySelector("#config");
const downloadForm = document.querySelector("#download");
const status = document.querySelector("#status");
const languageSelect = document.querySelector("#language");
const token = document.querySelector("#token");
const connections = document.querySelector("#connections");
const port = document.querySelector("#port");
const autoCapture = document.querySelector("#autoCapture");
const url = document.querySelector("#url");

let currentLang = DEFAULT_LANGUAGE;

for (const lang of LANGUAGES) {
  languageSelect.add(new Option(lang.name, lang.code));
}

function applyLanguage(lang) {
  currentLang = LANGUAGES.some((item) => item.code === lang) ? lang : DEFAULT_LANGUAGE;
  document.documentElement.lang = currentLang;
  document.documentElement.dir = isRtl(currentLang) ? "rtl" : "ltr";
  document.title = t(currentLang, "appTitle");
  languageSelect.setAttribute("aria-label", t(currentLang, "languageLabel"));
  for (const el of document.querySelectorAll("[data-i18n]")) {
    el.textContent = t(currentLang, el.dataset.i18n);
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
} catch (error) {
  applyLanguage(DEFAULT_LANGUAGE);
  status.textContent = error.message;
}

languageSelect.addEventListener("change", async () => {
  applyLanguage(languageSelect.value);
  await chrome.storage.local.set({ language: currentLang });
});

configForm.addEventListener("submit", (event) => {
  event.preventDefault();
  void perform(configForm, async () => {
    const config = {
      token: token.value.trim().toUpperCase(),
      connections: connections.valueAsNumber,
      port: port.valueAsNumber,
      autoCapture: autoCapture.checked,
      language: currentLang,
    };
    await callBridge(config, "/health");
    await chrome.storage.local.set(config);
    return t(currentLang, "settingsSaved");
  });
});

downloadForm.addEventListener("submit", (event) => {
  event.preventDefault();
  void perform(downloadForm, async () => {
    const directUrl = httpUrl(url.value);
    if (!directUrl) throw new Error(t(currentLang, "invalidUrl"));
    const config = await settings();
    const job = await callBridge(config, "/downloads", {
      url: directUrl,
      connections: config.connections,
      fromBrowser: true,
    });
    url.value = "";
    if (job.status === "awaiting_confirmation") return t(currentLang, "confirmInDesktop");
    return t(currentLang, "addedToQueue", job.id);
  });
});

async function perform(form, action) {
  const button = form.querySelector("button");
  button.disabled = true;
  status.textContent = t(currentLang, "connecting");
  try {
    status.textContent = await action();
  } catch (error) {
    status.textContent = error.message;
  } finally {
    button.disabled = false;
  }
}
