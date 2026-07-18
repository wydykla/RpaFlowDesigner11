/**
 * element-picker.js - 网页元素选择器
 * 注入页面后：hover 高亮元素 + 信息浮层 → click 捕捉 → 返回数据
 */
(function () {
  // 如果是 iframe 或已经激活则跳过
  if (window.__elementPickerActive) return;
  window.__elementPickerActive = true;

  // ==================== 状态 ====================
  let hoveredEl = null;
  let captured = false;
  let cancelled = false;

  // ==================== 创建浮层 UI ====================

  // 高亮遮罩
  const highlight = document.createElement("div");
  highlight.id = "__ep_highlight";
  highlight.style.cssText = `
    position: fixed; pointer-events: none; z-index: 2147483646;
    border: 2px solid #185FA5; background: rgba(24,95,165,0.08);
    display: none; transition: all 0.05s ease;
    border-radius: 2px; box-sizing: border-box;
  `;
  document.body.appendChild(highlight);

  // 信息浮层
  const tooltip = document.createElement("div");
  tooltip.id = "__ep_tooltip";
  tooltip.style.cssText = `
    position: fixed; z-index: 2147483647; pointer-events: none;
    background: #1a1a2e; color: #fff; font-family: -apple-system, "Segoe UI", Roboto, sans-serif;
    font-size: 11px; line-height: 1.5; padding: 6px 10px;
    border-radius: 6px; max-width: 360px; display: none;
    box-shadow: 0 2px 12px rgba(0,0,0,0.25);
  `;
  document.body.appendChild(tooltip);

  // 提示条（顶部浮动）
  const banner = document.createElement("div");
  banner.id = "__ep_banner";
  banner.style.cssText = `
    position: fixed; top: 12px; left: 50%; transform: translateX(-50%);
    z-index: 2147483647; pointer-events: none;
    background: #1a1a2e; color: #fff; font-family: -apple-system, "Segoe UI", Roboto, sans-serif;
    font-size: 13px; padding: 8px 18px; border-radius: 8px;
    box-shadow: 0 2px 16px rgba(0,0,0,0.3);
    white-space: nowrap;
  `;
  banner.innerHTML =
    '<span style="background:#185FA5;padding:2px 6px;border-radius:3px;font-size:11px;margin-right:6px;">Click</span>点击元素捕捉  <span style="color:#9ca3af;margin:0 4px;">|</span>  <span style="background:#6b7280;padding:2px 6px;border-radius:3px;font-size:11px;margin-right:6px;">Esc</span>取消';
  document.body.appendChild(banner);

  // ==================== 事件处理 ====================

  document.addEventListener("mousemove", onMouseMove, { capture: true, passive: true });
  document.addEventListener("click", onClick, { capture: true });
  document.addEventListener("keydown", onKeyDown, { capture: true });

  function onMouseMove(e) {
    if (captured || cancelled) return;

    // 获取鼠标下方元素（排除我们自己的 UI）
    const el = document.elementFromPoint(e.clientX, e.clientY);
    if (!el || isOwnElement(el)) {
      clearHighlight();
      return;
    }

    if (hoveredEl === el) return;
    hoveredEl = el;

    updateHighlight(el);
    updateTooltip(el, e);
  }

  function onClick(e) {
    if (captured || cancelled) return;

    const el = document.elementFromPoint(e.clientX, e.clientY);
    if (!el || isOwnElement(el)) return;

    e.preventDefault();
    e.stopPropagation();
    e.stopImmediatePropagation();

    captured = true;
    const data = extractElementData(el);

    updateHighlight(el, "#1D9E75");
    tooltip.innerHTML =
      '<div style="color:#5DCAA5;font-weight:500;font-size:12px;">已捕捉</div>' +
      formatTooltipContent(data);
    tooltip.style.display = "block";

    banner.innerHTML =
      '<span style="color:#5DCAA5;font-size:13px;">元素已捕捉</span>' +
      '  <span style="color:#9ca3af;margin-left:8px;font-size:11px;">数据已保存到弹窗</span>';

    // 发送数据回 background
    setTimeout(() => {
      chrome.runtime.sendMessage({
        action: "elementCaptured",
        elementData: data,
      });
    }, 300);

    // 延迟清理
    setTimeout(cleanup, 2000);
  }

  function onKeyDown(e) {
    if (e.key === "Escape") {
      cancelled = true;
      banner.innerHTML =
        '<span style="color:#F09595;font-size:13px;">已取消元素选择</span>';
      banner.style.background = "#72243E";
      setTimeout(sendCancel, 200);
      setTimeout(cleanup, 1500);
    }
  }

  // ==================== 高亮更新 ====================
  function updateHighlight(el, color) {
    const rect = el.getBoundingClientRect();
    highlight.style.display = "block";
    highlight.style.top = rect.top + "px";
    highlight.style.left = rect.left + "px";
    highlight.style.width = rect.width + "px";
    highlight.style.height = rect.height + "px";
    if (color) {
      highlight.style.borderColor = color;
      highlight.style.background = color.replace(")", ",0.12)");
    } else {
      highlight.style.borderColor = "#185FA5";
      highlight.style.background = "rgba(24,95,165,0.08)";
    }
  }

  function clearHighlight() {
    hoveredEl = null;
    highlight.style.display = "none";
    tooltip.style.display = "none";
  }

  // ==================== 浮层更新 ====================
  function updateTooltip(el, e) {
    const data = extractQuickInfo(el);
    tooltip.innerHTML = formatTooltipContent(data);
    tooltip.style.display = "block";

    // 定位浮层：优先在鼠标右下方，避免超出视口
    const gap = 12;
    let left = e.clientX + gap;
    let top = e.clientY + gap;

    const tw = tooltip.offsetWidth;
    const th = tooltip.offsetHeight;
    const vw = window.innerWidth;
    const vh = window.innerHeight;

    if (left + tw > vw - 10) left = e.clientX - tw - gap;
    if (top + th > vh - 10) top = e.clientY - th - gap;
    if (left < 10) left = 10;
    if (top < 10) top = 10;

    tooltip.style.left = left + "px";
    tooltip.style.top = top + "px";
  }

  // ==================== 数据提取 ====================
  function extractQuickInfo(el) {
    return {
      tag: el.tagName.toLowerCase(),
      id: el.id || null,
      className: typeof el.className === "string" ? el.className : "",
      rect: el.getBoundingClientRect(),
      text: (el.textContent || "").trim().slice(0, 80),
    };
  }

  function extractElementData(el) {
    const rect = el.getBoundingClientRect();
    const computed = window.getComputedStyle(el);

    // 属性
    const attributes = {};
    for (const attr of el.attributes || []) {
      attributes[attr.name] = attr.value;
    }

    // 精选 CSS 属性
    const cssProps = [
      "display", "position", "top", "right", "bottom", "left",
      "width", "height", "min-width", "min-height", "max-width", "max-height",
      "margin", "padding", "border",
      "color", "background-color", "background-image",
      "font-family", "font-size", "font-weight", "line-height",
      "text-align", "text-decoration",
      "opacity", "visibility", "overflow",
      "z-index", "cursor", "box-sizing",
      "flex-direction", "flex-wrap", "justify-content", "align-items",
      "grid-template-columns", "grid-template-rows", "gap",
      "border-radius", "box-shadow",
    ];
    const styles = {};
    cssProps.forEach((prop) => {
      const val = computed.getPropertyValue(prop);
      if (val && val !== "none" && val !== "normal" && val !== "auto") {
        styles[prop] = val;
      }
    });

    // CSS 选择器（优先 id，否则 标签.class:nth-child 逐级回溯）
    function getCssSelector(el) {
      if (el.id) return `#${CSS.escape(el.id)}`;
      const parts = [];
      let current = el;
      while (current && current.nodeType === 1 && parts.length < 6) {
        if (current === document.body) { parts.unshift("body"); break; }
        let selector = current.tagName.toLowerCase();
        if (current.id) { parts.unshift(`#${CSS.escape(current.id)}`); break; }
        const parent = current.parentElement;
        if (parent) {
          const siblings = Array.from(parent.children).filter((c) => c.tagName === current.tagName);
          const index = Array.from(parent.children).indexOf(current) + 1;
          if (siblings.length > 1) selector += `:nth-child(${index})`;
        }
        if (typeof current.className === "string" && current.className.trim()) {
          const cls = current.className.trim().split(/\s+/)[0];
          selector += `.${CSS.escape(cls)}`;
        }
        parts.unshift(selector);
        current = parent;
      }
      return parts.join(" > ");
    }

    // XPath
    function getXPath(el) {
      if (el === document.body) return "/html/body";
      if (el.id) return `//*[@id="${el.id}"]`;

      let path = "";
      let current = el;
      while (current && current.nodeType === 1) {
        let index = 1;
        let sibling = current.previousElementSibling;
        while (sibling) {
          if (sibling.tagName === current.tagName) index++;
          sibling = sibling.previousElementSibling;
        }
        const tag = current.tagName.toLowerCase();
        path = `/${tag}[${index}]${path}`;
        current = current.parentElement;
      }
      return path;
    }

    // 子元素树
    function getChildTree(el, depth) {
      if (depth === undefined) depth = 0;
      if (depth > 4) return null;
      const children = [];
      for (const child of el.children) {
        const info = {
          tag: child.tagName.toLowerCase(),
          id: child.id || null,
          className: typeof child.className === "string" ? child.className.split(" ").slice(0, 3).join(" ") : "",
          text: (child.childNodes.length === 1 && child.childNodes[0].nodeType === 3)
            ? child.textContent.trim().slice(0, 60)
            : null,
          childCount: child.children.length,
        };
        if (depth < 2) {
          info.children = getChildTree(child, depth + 1);
        }
        children.push(info);
      }
      return children.length > 0 ? children : null;
    }

    return {
      tag: el.tagName.toLowerCase(),
      id: el.id || null,
      className: typeof el.className === "string" ? el.className : "",
      attributes,
      xpath: getXPath(el),
      cssSelector: getCssSelector(el),
      text: el.textContent ? el.textContent.trim() : "",
      innerText: el.innerText ? el.innerText.trim() : "",
      html: el.outerHTML.length > 5000 ? el.outerHTML.slice(0, 5000) + "\n... (截断)" : el.outerHTML,
      innerHtml: el.innerHTML.length > 10000 ? el.innerHTML.slice(0, 10000) + "\n... (截断)" : el.innerHTML,
      rect: {
        x: Math.round(rect.x),
        y: Math.round(rect.y),
        width: Math.round(rect.width),
        height: Math.round(rect.height),
        top: Math.round(rect.top),
        right: Math.round(rect.right),
        bottom: Math.round(rect.bottom),
        left: Math.round(rect.left),
      },
      styles,
      children: getChildTree(el),
      hasChildren: el.children.length > 0,
      childCount: el.children.length,
    };
  }

  // ==================== 浮层内容 ====================
  function formatTooltipContent(data) {
    const tag = data.tag || "";
    const id = data.id ? `#${data.id}` : "";
    const cls =
      typeof data.className === "string" && data.className
        ? "." + data.className.split(" ").slice(0, 2).join(".")
        : "";
    const dims =
      data.rect
        ? `${Math.round(data.rect.width)} × ${Math.round(data.rect.height)}`
        : "";

    return `
      <div style="color:#85B7EB;font-weight:500;margin-bottom:2px;">&lt;<span style="color:#5DCAA5;">${tag}</span>${id}<span style="color:#FAEEDA;">${cls}</span>&gt;</div>
      <div style="color:#9ca3af;font-size:10px;">${dims}${data.text ? "  " + escapeHtml(data.text).slice(0, 40) : ""}</div>
    `;
  }

  // ==================== 清理 ====================
  function cleanup() {
    document.removeEventListener("mousemove", onMouseMove, { capture: true });
    document.removeEventListener("click", onClick, { capture: true });
    document.removeEventListener("keydown", onKeyDown, { capture: true });

    fadeOut(highlight);
    fadeOut(tooltip);
    fadeOut(banner);

    setTimeout(() => {
      [highlight, tooltip, banner].forEach((el) => {
        if (el && el.parentNode) el.parentNode.removeChild(el);
      });
    }, 300);

    window.__elementPickerActive = false;
  }

  function sendCancel() {
    chrome.runtime.sendMessage({
      action: "elementPickerCancelled",
    });
  }

  function fadeOut(el) {
    el.style.opacity = "0";
    el.style.transition = "opacity 0.2s";
  }

  // ==================== 工具函数 ====================

  function isOwnElement(el) {
    return el.id === "__ep_highlight" || el.id === "__ep_tooltip" || el.id === "__ep_banner";
  }

  function escapeHtml(s) {
    return s
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  console.log("[广东灵智RPA-网页捕捉器] 元素选择器已激活 — 移动鼠标浏览元素，点击捕捉，Esc 取消");
})();
