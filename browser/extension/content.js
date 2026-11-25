"use strict";

/**
 * Universal Media Downloader - In-Page Video Download Pill (Shadow DOM Isolated).
 * Attaches a sleek hover button over web videos to trigger 1-click video and audio downloads.
 */

(function () {
  if (window.__UMD_CONTENT_SCRIPT_INJECTED__) return;
  window.__UMD_CONTENT_SCRIPT_INJECTED__ = true;

  const MIN_WIDTH = 220;
  const MIN_HEIGHT = 140;
  let activeVideo = null;
  let hideTimeout = null;

  // Create isolated Shadow DOM host element
  const host = document.createElement("div");
  host.id = "umd-video-pill-host";
  host.style.position = "absolute";
  host.style.zIndex = "2147483647";
  host.style.pointerEvents = "none";
  host.style.display = "none";

  const shadow = host.attachShadow({ mode: "open" });
  shadow.innerHTML = `
    <style>
      .pill-container {
        pointer-events: auto;
        display: inline-flex;
        flex-direction: column;
        background: rgba(15, 23, 42, 0.92);
        backdrop-filter: blur(8px);
        -webkit-backdrop-filter: blur(8px);
        border: 1px solid rgba(56, 189, 248, 0.4);
        border-radius: 8px;
        box-shadow: 0 4px 16px rgba(0, 0, 0, 0.5), 0 0 8px rgba(56, 189, 248, 0.2);
        padding: 4px;
        font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, Helvetica, Arial, sans-serif;
        font-size: 12px;
        color: #f8fafc;
        transition: opacity 0.2s ease, transform 0.2s ease;
        user-select: none;
      }
      .pill-header {
        display: flex;
        align-items: center;
        gap: 6px;
        padding: 4px 8px;
        cursor: pointer;
        font-weight: 600;
        color: #38bdf8;
      }
      .pill-header svg {
        width: 14px;
        height: 14px;
        fill: currentColor;
      }
      .pill-menu {
        display: none;
        flex-direction: column;
        gap: 2px;
        margin-top: 4px;
        border-top: 1px solid rgba(51, 65, 85, 0.6);
        padding-top: 4px;
      }
      .pill-container:hover .pill-menu,
      .pill-container.open .pill-menu {
        display: flex;
      }
      .menu-btn {
        display: flex;
        align-items: center;
        gap: 6px;
        padding: 5px 8px;
        background: transparent;
        border: none;
        border-radius: 4px;
        color: #e2e8f0;
        font-size: 11px;
        font-weight: 500;
        cursor: pointer;
        text-align: left;
        white-space: nowrap;
        transition: background 0.15s ease, color 0.15s ease;
      }
      .menu-btn:hover {
        background: rgba(56, 189, 248, 0.18);
        color: #38bdf8;
      }
      .menu-btn svg {
        width: 12px;
        height: 12px;
        fill: currentColor;
      }
    </style>
    <div class="pill-container" id="container">
      <div class="pill-header" id="header">
        <svg viewBox="0 0 24 24"><path d="M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm-1 14l-4-4 1.41-1.41L11 13.17V7h2v6.17l2.59-2.58L17 12l-5 4z"/></svg>
        <span>Download</span>
      </div>
      <div class="pill-menu" id="menu">
        <button class="menu-btn" id="btnVideo">
          <svg viewBox="0 0 24 24"><path d="M4 6H2v14c0 1.1.9 2 2 2h14v-2H4V6zm16-4H8c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h12c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2zm-8 12.5v-9l6 4.5-6 4.5z"/></svg>
          Download Video (MP4)
        </button>
        <button class="menu-btn" id="btnAudio">
          <svg viewBox="0 0 24 24"><path d="M12 3v10.55c-.59-.34-1.27-.55-2-.55-2.21 0-4 1.79-4 4s1.79 4 4 4 4-1.79 4-4V7h4V3h-6z"/></svg>
          Extract Audio (MP3)
        </button>
        <button class="menu-btn" id="btnApp">
          <svg viewBox="0 0 24 24"><path d="M19 19H5V5h7V3H5c-1.11 0-2 .9-2 2v14c0 1.1.89 2 2 2h14c1.1 0 2-.9 2-2v-7h-2v7zM14 3v2h3.59l-9.83 9.83 1.41 1.41L19 6.41V10h2V3h-7z"/></svg>
          Open in App
        </button>
      </div>
    </div>
  `;

  document.documentElement.appendChild(host);

  const container = shadow.getElementById("container");
  const btnVideo = shadow.getElementById("btnVideo");
  const btnAudio = shadow.getElementById("btnAudio");
  const btnApp = shadow.getElementById("btnApp");

  function resolveTargetUrl(video) {
    if (!video) return location.href;

    // 1. YouTube specific
    if (/(^|\.)youtube\.com$/.test(location.hostname)) {
      return location.href;
    }

    // 2. Social media feed posts (Reddit, Instagram, TikTok, LinkedIn, Twitter/X, Facebook)
    const postContainer = video.closest(
      'article, [role="article"], shreddit-post, .tiktok-feed-item, div[data-testid="tweet"]'
    );
    if (postContainer) {
      // Find permalink anchor in post
      const anchors = postContainer.querySelectorAll('a[href*="/p/"], a[href*="/reel/"], a[href*="/video/"], a[href*="/status/"], a[href*="/comments/"]');
      for (const a of anchors) {
        if (a.href && /^https?:\/\//i.test(a.href)) {
          return a.href;
        }
      }
    }

    // 3. Direct video source fallback
    const src = video.currentSrc || video.src;
    if (src && /^https?:\/\//i.test(src) && !src.startsWith("blob:")) {
      return src;
    }

    return location.href;
  }

  function positionPill(video) {
    if (!video) return;
    const rect = video.getBoundingClientRect();
    if (rect.width < MIN_WIDTH || rect.height < MIN_HEIGHT) {
      host.style.display = "none";
      return;
    }

    const scrollX = window.scrollX || document.documentElement.scrollLeft;
    const scrollY = window.scrollY || document.documentElement.scrollTop;

    // Place pill inside the top-right corner of the video player
    const top = rect.top + scrollY + 12;
    const left = rect.right + scrollX - 140;

    host.style.top = `${Math.max(0, top)}px`;
    host.style.left = `${Math.max(0, left)}px`;
    host.style.display = "block";
  }

  function handleMouseEnter(e) {
    if (e.altKey) return; // Alt-key bypass
    const video = e.target;
    if (video.nodeName !== "VIDEO") return;

    if (hideTimeout) {
      clearTimeout(hideTimeout);
      hideTimeout = null;
    }

    activeVideo = video;
    positionPill(video);
  }

  function handleMouseLeave() {
    hideTimeout = setTimeout(() => {
      host.style.display = "none";
      activeVideo = null;
    }, 800);
  }

  // Prevent pill from closing when hovering over the pill itself
  container.addEventListener("mouseenter", () => {
    if (hideTimeout) {
      clearTimeout(hideTimeout);
      hideTimeout = null;
    }
  });

  container.addEventListener("mouseleave", handleMouseLeave);

  btnVideo.addEventListener("click", () => {
    const url = resolveTargetUrl(activeVideo);
    chrome.runtime.sendMessage({ action: "download_media", url: url, audio_only: false });
    host.style.display = "none";
  });

  btnAudio.addEventListener("click", () => {
    const url = resolveTargetUrl(activeVideo);
    chrome.runtime.sendMessage({ action: "download_media", url: url, audio_only: true });
    host.style.display = "none";
  });

  btnApp.addEventListener("click", () => {
    const url = resolveTargetUrl(activeVideo);
    chrome.runtime.sendMessage({ action: "open_in_app", url: url });
    host.style.display = "none";
  });

  // Track video elements dynamically on the page
  document.addEventListener("mouseenter", (e) => {
    if (e.target && e.target.nodeName === "VIDEO") {
      handleMouseEnter(e);
    }
  }, true);

  document.addEventListener("mouseleave", (e) => {
    if (e.target && e.target.nodeName === "VIDEO") {
      handleMouseLeave();
    }
  }, true);

  window.addEventListener("scroll", () => {
    if (activeVideo && host.style.display !== "none") {
      positionPill(activeVideo);
    }
  }, { passive: true });

  // Bypass modifier tracking (holding Alt or Shift allows native browser download)
  let lastBypassSent = "";
  let lastBypassAt = 0;

  function isBypassHeld(e) {
    return Boolean(e && (e.altKey || e.shiftKey));
  }

  function getLinkFromEvent(e) {
    const path = e.composedPath ? e.composedPath() : [];
    for (const el of path) {
      if (el && (el.nodeName === "A" || el.nodeName === "AREA") && el.href) {
        return el.href;
      }
    }
    return undefined;
  }

  function handleBypassPointer(e) {
    if (!isBypassHeld(e)) return;
    const linkUrl = getLinkFromEvent(e);
    const now = Date.now();
    const sig = linkUrl || "";
    if (sig === lastBypassSent && now - lastBypassAt < 1000) return;
    lastBypassSent = sig;
    lastBypassAt = now;
    if (chrome && chrome.runtime && chrome.runtime.sendMessage) {
      chrome.runtime.sendMessage({
        action: "register_bypass",
        url: linkUrl,
        timestamp: now,
      });
    }
  }

  window.addEventListener("mousedown", handleBypassPointer, { capture: true, passive: true });
  window.addEventListener("click", handleBypassPointer, { capture: true, passive: true });
})();
