/**
 * content.js - 常驻内容脚本（参考 K-RPA 思路：动作逻辑放在 content 里）
 * 随页面加载常驻，真正在页面内执行 RPA 动作（点击/输入/提取/等待/滚动/校验/高亮），
 * 由 background 通过 chrome.tabs.sendMessage 转发设计器下发的命令。
 *
 * 说明：content script 与页面的主世界(main world)是隔离的(isolated world)，
 * 但能访问同一份 DOM。对于绝大多数网页，用 el.click() / 原生事件派发即可触发页面逻辑。
 */

(function () {
  "use strict";

  function findElement(sel, type) {
    if (!sel) return null;
    // 不再静默吞掉异常：选择器语法错误会向上冒泡，由 runWebCommand 顶层 catch 返回具体错误信息，
    // 否则会被误报成「未找到元素」。
    const t = (type || "css").toLowerCase();
    if (t === "xpath") {
      return document.evaluate(
        sel,
        document,
        null,
        XPathResult.FIRST_ORDERED_NODE_TYPE,
        null
      ).singleNodeValue;
    }
    return document.querySelector(sel);
  }

  /** 返回所有匹配元素（用于校验/高亮，判断选择器是否唯一）。 */
  function findAllElements(sel, type) {
    if (!sel) return [];
    const t = (type || "css").toLowerCase();
    if (t === "xpath") {
      const list = [];
      const r = document.evaluate(
        sel,
        document,
        null,
        XPathResult.ORDERED_NODE_SNAPSHOT_TYPE,
        null
      );
      for (let i = 0; i < r.snapshotLength; i++) list.push(r.snapshotItem(i));
      return list;
    }
    return Array.from(document.querySelectorAll(sel));
  }

  /** 生成元素的简短描述，便于在设计器里显示校验结果。 */
  function describeElement(el) {
    if (!el || !el.tagName) return "(非元素节点)";
    const tag = el.tagName.toLowerCase();
    const id = el.id ? "#" + el.id : "";
    let cls = "";
    if (el.className && typeof el.className === "string") {
      const parts = el.className.trim().split(/\s+/).filter(Boolean).slice(0, 3);
      if (parts.length) cls = "." + parts.join(".");
    }
    let txt = (el.innerText || el.textContent || "").trim().replace(/\s+/g, " ");
    if (txt.length > 40) txt = txt.slice(0, 40) + "…";
    return `<${tag}${id}${cls}>` + (txt ? ` "${txt}"` : "");
  }

  /** 在页面上临时高亮一批元素（红色描边浮层），滚动到第一个，数秒后自动移除。 */
  function highlightElements(els, durationMs) {
    const boxes = [];
    els.forEach((el) => {
      if (!el || !el.getBoundingClientRect) return;
      const rect = el.getBoundingClientRect();
      if (rect.width === 0 && rect.height === 0) return;
      const box = document.createElement("div");
      box.className = "__rpa_highlight_box__";
      box.style.cssText = [
        "position:absolute",
        "z-index:2147483647",
        "pointer-events:none",
        "box-sizing:border-box",
        "border:2px solid #ff3b30",
        "background:rgba(255,59,48,0.15)",
        "box-shadow:0 0 0 2px rgba(255,59,48,0.35)",
        "border-radius:2px",
        "transition:opacity .3s ease",
        `left:${rect.left + window.scrollX}px`,
        `top:${rect.top + window.scrollY}px`,
        `width:${rect.width}px`,
        `height:${rect.height}px`,
      ].join(";");
      document.body.appendChild(box);
      boxes.push(box);
    });
    if (els[0] && els[0].scrollIntoView) {
      try {
        els[0].scrollIntoView({ block: "center", inline: "center", behavior: "smooth" });
      } catch (e) {
        els[0].scrollIntoView();
      }
    }
    const dur = durationMs || 2800;
    setTimeout(() => {
      boxes.forEach((b) => (b.style.opacity = "0"));
      setTimeout(() => boxes.forEach((b) => b.remove()), 350);
    }, dur);
  }

  function runWebCommand(command) {
    try {
      const action = command.action;

      // 兜底：校验/高亮的选择器应已由设计器转成 CSS；若仍是 UiPath 描述式，说明扩展版本过旧
      if (
        (action === "validate" || action === "highlight") &&
        typeof command.selector === "string" &&
        command.selector.indexOf("<webctrl") >= 0
      ) {
        return {
          ok: false,
          error:
            "选择器仍是 UiPath 描述式、未被转换为 CSS（请在 chrome://extensions 重新加载扩展并刷新目标网页）。",
        };
      }

      // 校验/高亮走多元素查找，其余动作用首个匹配元素
      if (action === "validate") {
        const els = findAllElements(command.selector, command.selectorType);
        const count = els.length;
        const pageUrl = location.href;
        const pageTitle = document.title;
        if (count === 0)
          return { ok: false, error: "❌ 未找到匹配元素（0 个）：" + command.selector, url: pageUrl, title: pageTitle };
        const first = describeElement(els[0]);
        if (count === 1)
          return { ok: true, data: "✅ 校验通过：唯一匹配 1 个元素 → " + first, url: pageUrl, title: pageTitle };
        return {
          ok: true,
          data: `⚠️ 校验通过但不唯一：匹配 ${count} 个元素（建议细化选择器）→ 首个 ${first}`,
          url: pageUrl, title: pageTitle,
        };
      }

      if (action === "highlight") {
        const els = findAllElements(command.selector, command.selectorType);
        const pageUrl = location.href;
        const pageTitle = document.title;
        if (els.length === 0)
          return { ok: false, error: "❌ 未找到可高亮的元素：" + command.selector, url: pageUrl, title: pageTitle };
        highlightElements(els);
        return { ok: true, data: `🔦 已在页面高亮 ${els.length} 个匹配元素（约 3 秒）`, url: pageUrl, title: pageTitle };
      }

      const el = command.selector ? findElement(command.selector, command.selectorType) : null;

      switch (action) {
        case "click": {
          if (!el) return { ok: false, error: "元素未找到: " + command.selector };
          el.scrollIntoView({ block: "center", inline: "center" });
          el.click();
          return { ok: true, data: "已点击元素" };
        }
        case "input": {
          if (!el) return { ok: false, error: "元素未找到: " + command.selector };
          el.focus();
          const proto =
            el.tagName === "TEXTAREA"
              ? HTMLTextAreaElement.prototype
              : HTMLInputElement.prototype;
          const setter = Object.getOwnPropertyDescriptor(proto, "value")?.set;
          if (setter) setter.call(el, command.value ?? "");
          el.dispatchEvent(new Event("input", { bubbles: true }));
          el.dispatchEvent(new Event("change", { bubbles: true }));
          return { ok: true, data: "已输入文本" };
        }
        case "extract": {
          if (!el) return { ok: false, error: "元素未找到: " + command.selector };
          const val = el.innerText || el.value || el.textContent || "";
          return { ok: true, data: val.trim() };
        }
        case "wait": {
          return el
            ? { ok: true, data: "元素已存在" }
            : { ok: false, error: "元素未找到(等待)" };
        }
        case "scroll": {
          const d = (command.value || "down").toLowerCase();
          window.scrollBy(0, d === "up" ? -400 : 400);
          return { ok: true, data: "已滚动页面" };
        }
        default:
          return {
            ok: false,
            error:
              "未知动作: " + action +
              "（请确认：① 在 chrome://extensions 点击本扩展的「重新加载」；② 刷新目标网页标签页，让新脚本生效）",
          };
      }
    } catch (e) {
      return { ok: false, error: e.message };
    }
  }

  chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
    if (msg && msg.type === "rpa-exec" && msg.command) {
      // 同步返回一个 Promise（返回 truthy 值保持消息通道）
      const result = runWebCommand(msg.command);
      sendResponse(result);
      return true;
    }
    return false;
  });
})();
