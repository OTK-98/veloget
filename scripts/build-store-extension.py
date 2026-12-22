#!/usr/bin/env python3
"""Build a Chrome Web Store-compliant VeloGet Integration Module zip + 24-bit RGB store assets."""
from __future__ import annotations

import json
import re
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

REPO_ROOT = Path(__file__).resolve().parent.parent
EXT_DIR = REPO_ROOT / "extension"
ASSETS_DIR = REPO_ROOT / "assets"

FORBIDDEN_RE = re.compile(r"youtube|youtu\.be|ytd-|yt-navigate|ytIdPattern|shorts", re.IGNORECASE)


def replace_once(src: str, old: str, new: str, label: str) -> str:
    count = src.count(old)
    if count != 1:
        raise RuntimeError(f"Expected 1 occurrence for {label}, found {count}")
    return src.replace(old, new, 1)


def strip_youtube_from_content_js(src: str) -> str:
    src = replace_once(
        src,
        "  const youtube = /(^|\\.)(youtube\\.com|youtube-nocookie\\.com)$/i.test(location.hostname);\n",
        "",
        "youtube host flag",
    )
    src = replace_once(
        src,
        "  const ytIdPattern = /^[A-Za-z0-9_-]{6,20}$/;\n",
        "",
        "ytIdPattern",
    )
    src = replace_once(
        src,
        '  let lastYouTubeKey = "";\n',
        "",
        "lastYouTubeKey",
    )
    src = replace_once(
        src,
        """    button.shorts {
      width: 44px;
      height: 44px;
      border-color: rgba(34, 211, 238, 0.45);
      background: rgba(15, 23, 42, 0.78);
      color: #67e8f9;
      backdrop-filter: blur(8px);
      margin-bottom: 12px;
    }
""",
        "",
        "shorts CSS",
    )
    src = replace_once(
        src,
        "    button.shorts svg { width: 20px; height: 20px; }\n",
        "",
        "shorts svg CSS",
    )
    src = replace_once(
        src,
        """    const ytState = youtubeState();
    const label = ytState?.mode === "playlist" ? ui.strings.playlistTitle : ui.strings.btnDownloadQualities;""",
        "    const label = ui.strings.btnDownloadQualities;",
        "applyUi label",
    )
    src = replace_once(
        src,
        "    hidePageBtn.hidden = youtube;\n",
        "    hidePageBtn.hidden = false;\n",
        "hidePageBtn.hidden",
    )
    src = replace_once(
        src,
        """  function youtubeState() {
    if (!youtube || window !== window.top) return null;
    if (location.pathname === "/watch") {
      const id = new URLSearchParams(location.search).get("v");
      if (id && ytIdPattern.test(id)) {
        return { mode: "watch", id, url: `https://www.youtube.com/watch?v=${id}` };
      }
    }
    const shortsMatch = location.pathname.match(/^\\/shorts\\/([A-Za-z0-9_-]{6,20})(?:\\/|$)/);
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

""",
        "",
        "youtubeState function",
    )
    src = replace_once(
        src,
        "    if (youtube) return youtubeState()?.url ?? null;\n",
        "",
        "mediaUrl youtube branch",
    )
    src = replace_once(
        src,
        """  function findFirstVisible(selectors) {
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

""",
        "",
        "findYouTubeAnchor",
    )
    src = replace_once(
        src,
        """  function updateButtonTheme(mode = "watch", floating = false) {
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
  }""",
        """  function updateButtonTheme() {
    button.classList.remove("light", "playlist-pill");
    button.classList.add("floating");
    buttonLabel.hidden = true;
  }""",
        "updateButtonTheme",
    )
    src = replace_once(
        src,
        """    const ytState = youtubeState();
    if (ytState?.mode === "playlist") return;\n""",
        "",
        "schedulePrefetch playlist guard",
    )
    src = replace_once(
        src,
        """  function setTarget(targetAnchor, element, inlineMode = false, ytMode = "watch") {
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
  }""",
        """  function setTarget(targetAnchor, element) {
    if (targetAnchor === anchor && element === media && (!targetAnchor || buttonHost.parentElement === document.documentElement)) return;
    hidePanel();
    resizeObserver.disconnect();
    anchor = targetAnchor;
    media = element;
    if (!anchor) {
      buttonHost.remove();
      return;
    }
    resizeObserver.observe(anchor);
    if (media && media !== anchor) resizeObserver.observe(media);
    buttonHost.style.position = "fixed";
    buttonHost.style.marginInlineStart = "0";
    buttonHost.style.zIndex = "2147483647";
    document.documentElement.append(buttonHost);
    if (!panelHost.isConnected) document.documentElement.append(panelHost);
  }""",
        "setTarget and placeYouTube",
    )
    src = replace_once(
        src,
        """    if (youtube) {
      placeYouTube();
      return;
    }
""",
        "",
        "place() youtube guard",
    )
    src = replace_once(
        src,
        "    if (hiddenOnPage || (!youtube && !media) || placementScheduled) return;\n",
        "    if (hiddenOnPage || !media || placementScheduled) return;\n",
        "updatePlacement guard",
    )
    src = replace_once(
        src,
        """  if (youtube) {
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
  }""",
        """  document.addEventListener("pointerover", show, true);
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
  showMedia(document.querySelector("video, audio"));""",
        "init listener block",
    )
    src = replace_once(
        src,
        """    const ytState = youtubeState();
    let url = mediaUrl(media);
    if (!url && media && /(^|\\.)facebook\\.com$/i.test(location.hostname)) {
      url = await hydrateFacebookFeedUrl(media);
    }
    if (!url) {
      if (!youtube && media) {""",
        """    let url = mediaUrl(media);
    if (!url && media && /(^|\\.)facebook\\.com$/i.test(location.hostname)) {
      url = await hydrateFacebookFeedUrl(media);
    }
    if (!url) {
      if (media) {""",
        "click handler ytState",
    )
    src = replace_once(
        src,
        """    titleEl.textContent = ytState?.mode === "playlist" ? ui.strings.playlistTitle : ui.strings.btnDownloadQualities;""",
        "    titleEl.textContent = ui.strings.btnDownloadQualities;",
        "click titleEl",
    )
    src = replace_once(
        src,
        """      if (ytState?.mode === "playlist") {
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

""",
        "",
        "click playlist inspect branch",
    )
    src = replace_once(
        src,
        "  let mutationTimer = 0;\n",
        "",
        "unused mutationTimer",
    )
    return src


def load_font(size: int, bold: bool = False) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    candidates = [
        r"C:\Windows\Fonts\segoeuib.ttf" if bold else r"C:\Windows\Fonts\segoeui.ttf",
        r"C:\Windows\Fonts\arialbd.ttf" if bold else r"C:\Windows\Fonts\arial.ttf",
    ]
    for path in candidates:
        if Path(path).exists():
            return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def make_gradient_bg(w: int, h: int) -> Image.Image:
    base = Image.new("RGB", (w, h), (10, 16, 29))
    draw = ImageDraw.Draw(base)
    for y in range(h):
        t = y / max(1, h - 1)
        r = int(10 + 7 * t)
        g = int(16 + 12 * t)
        b = int(29 + 18 * t)
        draw.line([(0, y), (w, y)], fill=(r, g, b))
    # Subtle teal/emerald glow orbs
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse((-w // 5, -h // 3, w // 2, h // 2), fill=(34, 211, 238, 34))
    gd.ellipse((w // 2, h // 3, w + w // 4, h + h // 3), fill=(52, 211, 153, 30))
    glow = glow.filter(ImageFilter.GaussianBlur(radius=90))
    return Image.alpha_composite(base.convert("RGBA"), glow).convert("RGB")


def paste_logo(img: Image.Image, xy: tuple[int, int], size: int) -> None:
    logo_path = ASSETS_DIR / "veloget-icon-512.png"
    logo = Image.open(logo_path).convert("RGBA").resize((size, size), Image.Resampling.LANCZOS)
    img.paste(logo, xy, logo)


def draw_screenshot_1(out_path: Path) -> None:
    """Hero screenshot: VeloGet Integration Module + Popup UI."""
    w, h = 1280, 800
    img = make_gradient_bg(w, h)
    d = ImageDraw.Draw(img)

    paste_logo(img, (86, 130), 84)
    d.text((190, 140), "VeloGet Integration Module", font=load_font(42, True), fill=(244, 248, 255))
    d.text((190, 194), "Seamless Chrome, Edge & Brave bridge for Windows", font=load_font(22), fill=(150, 227, 198))

    bullets = [
        "Automatic Native Messaging pairing — no token copy/paste",
        "Captures browser downloads to 8–32 parallel streams",
        "Smart minimum file size & excluded domains filter",
        "Live progress badge, Pause/Resume & 12 languages (RTL)",
    ]
    y = 290
    for text in bullets:
        d.ellipse((96, y + 7, 110, y + 21), fill=(52, 211, 153))
        d.text((128, y), text, font=load_font(23), fill=(210, 223, 240))
        y += 58

    d.rounded_rectangle((86, 560, 480, 620), radius=14, fill=(23, 61, 53), outline=(88, 199, 160), width=2)
    d.text((118, 576), "100% Local  •  Open Source (MIT)", font=load_font(21, True), fill=(150, 227, 198))

    # Popup Mockup Card on right
    px, py, pw, ph = 790, 96, 410, 610
    d.rounded_rectangle((px, py, px + pw, py + ph), radius=22, fill=(18, 25, 39), outline=(45, 62, 92), width=2)
    paste_logo(img, (px + 24, py + 24), 40)
    d.text((px + 76, py + 26), "VeloGet", font=load_font(24, True), fill=(244, 248, 255))
    d.rounded_rectangle((px + 258, py + 28, px + 386, py + 62), radius=17, fill=(23, 61, 53), outline=(52, 211, 153), width=1)
    d.ellipse((px + 272, py + 41, px + 282, py + 51), fill=(52, 211, 153))
    d.text((px + 290, py + 34), "Connected", font=load_font(15, True), fill=(150, 227, 198))

    # Add URL box
    d.rounded_rectangle((px + 24, py + 92, px + pw - 24, py + 144), radius=12, fill=(11, 17, 29), outline=(45, 62, 92))
    d.text((px + 40, py + 107), "https://releases.ubuntu.com/...", font=load_font(16), fill=(148, 163, 184))
    d.rounded_rectangle((px + 24, py + 158, px + pw - 24, py + 206), radius=12, fill=(150, 227, 198))
    d.text((px + 132, py + 170), "Add Download", font=load_font(18, True), fill=(9, 42, 36))

    # Recent transfers
    d.text((px + 24, py + 236), "RECENT TRANSFERS", font=load_font(14, True), fill=(103, 232, 249))
    jobs = [
        ("ubuntu-24.04-desktop-amd64.iso", "64% · 18.4 MiB/s", 0.64, True),
        ("blender-4.3-windows-x64.zip", "100% · 342.1 MiB", 1.0, False),
        ("studio-recording-1080p.mp4", "42% · 11.2 MiB/s", 0.42, True),
    ]
    jy = py + 270
    for name, meta, prog, active in jobs:
        d.rounded_rectangle((px + 24, jy, px + pw - 24, jy + 92), radius=14, fill=(24, 34, 52), outline=(45, 62, 92))
        d.text((px + 40, jy + 14), name, font=load_font(15, True), fill=(241, 245, 249))
        d.rounded_rectangle((px + 40, jy + 46, px + pw - 40, jy + 55), radius=5, fill=(38, 52, 74))
        fill_w = int((pw - 80) * prog)
        bar_color = (52, 211, 153) if prog >= 1.0 else (34, 211, 238)
        d.rounded_rectangle((px + 40, jy + 46, px + 40 + fill_w, jy + 55), radius=5, fill=bar_color)
        d.text((px + 40, jy + 63), meta, font=load_font(13), fill=(148, 163, 184))
        if active:
            d.rounded_rectangle((px + pw - 102, jy + 58, px + pw - 40, jy + 82), radius=8, fill=(36, 52, 78))
            d.text((px + pw - 90, jy + 61), "Pause", font=load_font(13, True), fill=(226, 232, 240))
        jy += 106

    img.save(out_path, "PNG")


def draw_screenshot_2(out_path: Path) -> None:
    """Zero-config pairing & smart capture controls."""
    w, h = 1280, 800
    img = make_gradient_bg(w, h)
    d = ImageDraw.Draw(img)

    d.text((90, 96), "Zero-Config Local Pairing", font=load_font(44, True), fill=(244, 248, 255))
    d.text((90, 158), "Automatic setup between your browser and VeloGet Desktop via Native Messaging.", font=load_font(23), fill=(171, 189, 214))

    cards = [
        ("1. Install VeloGet", "Run VeloGet-Setup.exe once\non Windows 10 or 11.\nNative Messaging registers\nfor Chrome, Edge & Brave.", (34, 211, 238)),
        ("2. Enable Extension", "Open your browser and\nclick Enable when prompted.\nNo manual token copying\nor port configuration.", (52, 211, 153)),
        ("3. Download Faster", "Direct links & browser\ndownloads route cleanly\nto 8–32 parallel streams\non 127.0.0.1 loopback.", (150, 227, 198)),
    ]
    cx = 90
    for title, body, accent in cards:
        d.rounded_rectangle((cx, 258, cx + 340, 560), radius=20, fill=(20, 28, 44), outline=accent, width=2)
        d.text((cx + 30, 294), title, font=load_font(24, True), fill=accent)
        d.multiline_text((cx + 30, 356), body, font=load_font(20), fill=(214, 225, 242), spacing=12)
        cx += 380

    d.rounded_rectangle((90, 622, 1190, 710), radius=18, fill=(18, 26, 41), outline=(45, 62, 92), width=2)
    d.text((130, 650), "Security: Restricted strictly to http://127.0.0.1/*  •  Protected by 256-bit local Bearer Token  •  Zero telemetry", font=load_font(20, True), fill=(150, 227, 198))
    img.save(out_path, "PNG")


def draw_screenshot_3(out_path: Path) -> None:
    """Right-click context menu & 12-language RTL support."""
    w, h = 1280, 800
    img = make_gradient_bg(w, h)
    d = ImageDraw.Draw(img)

    d.text((90, 96), "Right-Click & 12 Languages", font=load_font(44, True), fill=(244, 248, 255))
    d.text((90, 158), "Send any link or HTML5 media element directly to VeloGet with full RTL layout support.", font=load_font(23), fill=(171, 189, 214))

    # Context menu card
    d.rounded_rectangle((90, 256, 590, 620), radius=20, fill=(20, 28, 44), outline=(45, 62, 92), width=2)
    d.text((126, 290), "Context Menu Actions", font=load_font(24, True), fill=(103, 232, 249))
    items = [
        ("Open link in new tab", False),
        ("Save link as...", False),
        ("Download with VeloGet", True),
        ("Copy link address", False),
    ]
    iy = 360
    for label, hl in items:
        if hl:
            d.rounded_rectangle((116, iy - 6, 560, iy + 42), radius=10, fill=(23, 61, 53), outline=(52, 211, 153), width=2)
            paste_logo(img, (130, iy + 3), 28)
            d.text((170, iy + 4), label, font=load_font(21, True), fill=(150, 227, 198))
        else:
            d.text((170, iy + 4), label, font=load_font(20), fill=(160, 174, 192))
        iy += 58

    # Language grid card
    d.rounded_rectangle((640, 256, 1190, 620), radius=20, fill=(20, 28, 44), outline=(45, 62, 92), width=2)
    d.text((676, 290), "12 Built-in Languages + RTL", font=load_font(24, True), fill=(150, 227, 198))
    langs = [
        "English", "Arabic (RTL)", "Francais",
        "Espanol", "Deutsch", "Portugues",
        "Russian", "Chinese", "Japanese",
        "Korean", "Turkce", "Hindi",
    ]
    lx, ly = 676, 362
    for idx, lang in enumerate(langs):
        col = idx % 3
        row = idx // 3
        bx = lx + col * 164
        by = ly + row * 58
        d.rounded_rectangle((bx, by, bx + 150, by + 42), radius=10, fill=(30, 41, 61), outline=(58, 78, 110))
        d.text((bx + 14, by + 10), lang, font=load_font(16, True), fill=(226, 232, 240))

    d.text((90, 670), "Smart Filters: Min file size (MB)  •  Excluded domains  •  1-click Pause 10m toggle", font=load_font(21), fill=(171, 189, 214))
    img.save(out_path, "PNG")


def draw_promo_small(out_path: Path) -> None:
    """Small promo tile 440x280 RGB PNG (no alpha)."""
    w, h = 440, 280
    img = make_gradient_bg(w, h)
    d = ImageDraw.Draw(img)
    paste_logo(img, (182, 34), 76)
    d.text((54, 132), "VeloGet Integration", font=load_font(34, True), fill=(244, 248, 255))
    d.text((66, 180), "Fast local browser bridge", font=load_font(22), fill=(150, 227, 198))
    d.rounded_rectangle((112, 222, 328, 254), radius=16, fill=(23, 61, 53), outline=(88, 199, 160))
    d.text((134, 229), "Chrome  •  Edge  •  Brave", font=load_font(14, True), fill=(150, 227, 198))
    img.save(out_path, "PNG")


def main() -> int:
    if len(sys.argv) != 2:
        print("Usage: build-store-extension.py <output_dir>")
        return 2

    out_dir = Path(sys.argv[1]).resolve()
    stage_dir = out_dir / "stage"
    if out_dir.exists():
        shutil.rmtree(out_dir)
    stage_dir.mkdir(parents=True)

    # 1. Copy extension files
    for item in EXT_DIR.iterdir():
        dest = stage_dir / item.name
        if item.is_dir():
            shutil.copytree(item, dest)
        else:
            shutil.copy2(item, dest)

    # 2. Rewrite manifest.json for Store compliance
    manifest_path = stage_dir / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["name"] = "VeloGet Integration Module"
    manifest["description"] = (
        "Companion integration module for VeloGet Windows Download Manager: "
        "accelerate downloads and manage transfers locally."
    )
    if manifest.get("content_scripts"):
        manifest["content_scripts"][0]["exclude_matches"] = [
            "*://*.youtube.com/*",
            "*://youtube.com/*",
            "*://*.youtu.be/*",
            "*://*.youtube-nocookie.com/*",
        ]
    manifest_path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

    # 3. Strip YouTube logic from staged content.js
    content_path = stage_dir / "content.js"
    stripped = strip_youtube_from_content_js(content_path.read_text(encoding="utf-8"))
    content_path.write_text(stripped, encoding="utf-8")

    # 4. Syntax-check both extension/ and staged JS files
    for label, folder in [("extension", EXT_DIR), ("store-stage", stage_dir)]:
        for js in sorted(folder.glob("*.js")):
            res = subprocess.run(["node", "--check", str(js)], capture_output=True, text=True)
            if res.returncode != 0:
                print(f"SYNTAX_ERR ({label}/{js.name}): {res.stderr}")
                return 1
            print(f"NODE_CHECK_OK {label}/{js.name}")

    # 5. Assert zero forbidden YouTube references across staged files (excluding manifest exclude_matches)
    for f in sorted(stage_dir.rglob("*")):
        if not f.is_file() or f.suffix.lower() not in {".js", ".html", ".css"}:
            continue
        text = f.read_text(encoding="utf-8")
        hits = FORBIDDEN_RE.findall(text)
        if hits:
            print(f"FORBIDDEN_MATCH in {f.name}: {set(hits)}")
            return 1
    print("STORE_COMPLIANCE_CHECK_OK (zero YouTube references in JS/HTML/CSS)")

    # 6. Create Chrome Web Store ZIP (forward slashes, root manifest.json)
    zip_path = out_dir / "veloget-chrome-webstore.zip"
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for f in sorted(stage_dir.rglob("*")):
            if f.is_file():
                zf.write(f, f.relative_to(stage_dir).as_posix())
    print(f"ZIP_CREATED: {zip_path} ({zip_path.stat().st_size} bytes)")

    # 7. Generate 24-bit RGB PNG store assets (no alpha)
    assets = [
        ("store-screenshot-1.png", draw_screenshot_1, (1280, 800)),
        ("store-screenshot-2.png", draw_screenshot_2, (1280, 800)),
        ("store-screenshot-3.png", draw_screenshot_3, (1280, 800)),
        ("promo-small-440x280.png", draw_promo_small, (440, 280)),
    ]
    for name, fn, expected_size in assets:
        p = out_dir / name
        fn(p)
        check = Image.open(p)
        assert check.mode == "RGB", f"{name} mode={check.mode}, expected RGB"
        assert check.size == expected_size, f"{name} size={check.size}, expected {expected_size}"
        print(f"PNG_OK: {name} {check.size} {check.mode} ({p.stat().st_size} bytes)")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
