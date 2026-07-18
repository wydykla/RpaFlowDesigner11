/**
 * background.js - Service Worker
 * 负责右键菜单、快捷键、截图、存储协调
 */

// ==================== 初始化 ====================

const DEFAULT_SETTINGS = {
  captureMode: "all",       // all | text | html | screenshot | metadata
  maxRecords: 200,
  exportFormat: "json",     // json | markdown
  autoCopy: false,          // 捕捉后自动复制到剪贴板
  notifyOnSuccess: true,
};

// ==================== 与桌面端 RPA 设计器通信 ====================
const DESIGNER_URL = "http://127.0.0.1:57999";

// 将捕获到的网页元素转发给本地运行的 RPA 设计器
async function forwardElementToDesigner(elementData, tab) {
  try {
    const payload = Object.assign({}, elementData, {
      pageUrl: tab && tab.url ? tab.url : "",
      pageTitle: tab && tab.title ? tab.title : "",
    });
    await fetch(`${DESIGNER_URL}/element`, {
      method: "POST",
      headers: { "Content-Type": "text/plain" },
      body: JSON.stringify(payload),
    });
  } catch (e) {
    // 设计器未运行 / 端口不可达 —— 静默忽略
  }
}

// 长轮询：设计器请求拾取时，激活浏览器内的元素选择器
let _pollingStarted = false;
function startDesignerPolling() {
  if (_pollingStarted) return;
  _pollingStarted = true;
  (async function poll() {
    try {
      const res = await fetch(`${DESIGNER_URL}/poll`, { cache: "no-store" });
      const data = await res.json();
      if (data && data.action === "pick") {
        const tab = await getActiveTab();
        if (tab) await activateElementPicker(tab);
      }
    } catch (e) {
      // 设计器未启动或网络错误 —— 等待后重试
    }
    setTimeout(poll, 1500);
  })();
}

// 安装时初始化设置 + 创建右键菜单
chrome.runtime.onInstalled.addListener(async () => {
  const stored = await chrome.storage.local.get("settings");
  if (!stored.settings) {
    await chrome.storage.local.set({ settings: DEFAULT_SETTINGS, captures: [] });
  }

  chrome.contextMenus.create({
    id: "capture-full",
    title: "捕捉页面 - 全部内容",
    contexts: ["page"],
  });
  chrome.contextMenus.create({
    id: "capture-text",
    title: "捕捉页面 - 仅正文",
    contexts: ["page"],
  });
  chrome.contextMenus.create({
    id: "capture-html",
    title: "捕捉页面 - HTML 源码",
    contexts: ["page"],
  });
  chrome.contextMenus.create({
    id: "capture-screenshot",
    title: "捕捉页面 - 截图",
    contexts: ["page"],
  });
  chrome.contextMenus.create({
    id: "capture-selection",
    title: "捕捉选中文字",
    contexts: ["selection"],
  });
  chrome.contextMenus.create({
    id: "capture-element",
    title: "选择网页元素",
    contexts: ["page"],
  });

  // 启动与设计器的长轮询（拾取通道）+ 执行通道轮询（「运行此指令」）
  ensurePolling();
});

// ==================== 右键菜单 ====================

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  const menuMap = {
    "capture-full": "all",
    "capture-text": "text",
    "capture-html": "html",
    "capture-screenshot": "screenshot",
  };

  if (info.menuItemId === "capture-selection") {
    await saveCapture({
      mode: "selection",
      tab,
      extra: { selectedText: info.selectionText },
    });
    return;
  }

  const mode = menuMap[info.menuItemId];
  if (mode) {
    await saveCapture({ mode, tab });
  }

  if (info.menuItemId === "capture-element") {
    await activateElementPicker(tab);
  }
});

// ==================== 快捷键 ====================

chrome.commands.onCommand.addListener(async (command) => {
  const tab = await getActiveTab();
  if (!tab) return;

  if (command === "capture-page") {
    const { settings } = await chrome.storage.local.get("settings");
    await saveCapture({ mode: settings?.captureMode || "all", tab });
  } else if (command === "capture-screenshot") {
    await saveCapture({ mode: "screenshot", tab });
  }
});

// ==================== 消息通道 ====================

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  (async () => {
    switch (msg.action) {
      case "capture": {
        const tab = await getActiveTab();
        if (!tab) {
          sendResponse({ error: "无法获取当前标签页" });
          return;
        }
        const result = await saveCapture({ mode: msg.mode || "all", tab });
        sendResponse(result);
        break;
      }
      case "getCaptures": {
        const data = await chrome.storage.local.get("captures");
        sendResponse({ captures: data.captures || [] });
        break;
      }
      case "deleteCapture": {
        const { captures } = await chrome.storage.local.get("captures");
        const updated = (captures || []).filter((c) => c.id !== msg.id);
        await chrome.storage.local.set({ captures: updated });
        sendResponse({ success: true });
        break;
      }
      case "clearAll": {
        await chrome.storage.local.set({ captures: [] });
        sendResponse({ success: true });
        break;
      }
      case "getSettings": {
        const { settings } = await chrome.storage.local.get("settings");
        sendResponse({ settings: settings || DEFAULT_SETTINGS });
        break;
      }
      case "saveSettings": {
        await chrome.storage.local.set({ settings: msg.settings });
        sendResponse({ success: true });
        break;
      }
      case "activatePicker": {
        const tab = await getActiveTab();
        if (!tab) {
          sendResponse({ error: "无法获取当前标签页" });
          return;
        }
        await activateElementPicker(tab);
        sendResponse({ success: true });
        break;
      }
      case "elementCaptured": {
        const tab = await getActiveTab();
        await saveElementCapture(tab, msg.elementData);
        sendResponse({ success: true });
        break;
      }
      case "elementPickerCancelled": {
        sendResponse({ success: true });
        break;
      }
      default:
        sendResponse({ error: "unknown action" });
    }
  })();
  return true; // 保持消息通道
});

// ==================== 核心捕捉逻辑 ====================

async function saveCapture({ mode, tab, extra }) {
  try {
    const capture = {
      id: `cap_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
      url: tab.url,
      title: tab.title,
      favicon: tab.favIconUrl || null,
      capturedAt: new Date().toISOString(),
      mode,
    };

    // 根据模式执行 content script 提取
    if (mode !== "screenshot") {
      const results = await chrome.scripting.executeScript({
        target: { tabId: tab.id },
        files: ["capture-content.js"],
      });

      if (results && results[0]) {
        const pageData = results[0].result;
        if (mode === "all") {
          capture.metadata = pageData.metadata;
          capture.text = pageData.text;
          capture.html = pageData.html;
          capture.links = pageData.links;
          capture.images = pageData.images;
          capture.structuredData = pageData.structuredData;
        } else if (mode === "text") {
          capture.text = pageData.text;
          capture.metadata = pageData.metadata;
        } else if (mode === "html") {
          capture.html = pageData.html;
          capture.metadata = pageData.metadata;
        } else if (mode === "metadata") {
          capture.metadata = pageData.metadata;
          capture.structuredData = pageData.structuredData;
        } else if (mode === "selection") {
          capture.text = extra?.selectedText || "";
          capture.metadata = pageData.metadata;
        }
      }
    }

    // 截图（all 模式或 screenshot 模式）
    if (mode === "screenshot" || mode === "all") {
      try {
        const dataUrl = await chrome.tabs.captureVisibleTab(tab.windowId, {
          format: "png",
        });
        capture.screenshot = dataUrl;
      } catch (e) {
        capture.screenshotError = "截图失败：可能页面权限不足";
      }
    }

    // 自动复制
    const { settings } = await chrome.storage.local.get("settings");
    if (settings?.autoCopy && capture.text) {
      // content script 无法直接操作剪贴板，这里用 offscreen 方式略过
      // 实际使用中可在 popup 中处理
    }

    // 存入列表（头部插入，限制数量）
    const data = await chrome.storage.local.get("captures");
    const captures = data.captures || [];
    captures.unshift(capture);

    const maxRec = settings?.maxRecords || DEFAULT_SETTINGS.maxRecords;
    if (captures.length > maxRec) {
      captures.length = maxRec;
    }
    await chrome.storage.local.set({ captures });

    // 通知
    if (settings?.notifyOnSuccess !== false) {
      showNotification("捕捉成功", capture.title);
    }

    return { success: true, capture };
  } catch (err) {
    console.error("[广东灵智RPA-网页捕捉器] 捕捉失败:", err);
    return { error: err.message };
  }
}

// ==================== 元素选择器 ====================

async function activateElementPicker(tab) {
  try {
    await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      files: ["element-picker.js"],
    });
  } catch (err) {
    console.error("[广东灵智RPA-网页捕捉器] 激活元素选择器失败:", err);
  }
}

async function saveElementCapture(tab, elementData) {
  try {
    const capture = {
      id: `cap_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`,
      url: tab.url,
      title: tab.title,
      favicon: tab.favIconUrl || null,
      capturedAt: new Date().toISOString(),
      mode: "element",
      element: elementData,
    };

    const { settings } = await chrome.storage.local.get("settings");
    const data = await chrome.storage.local.get("captures");
    const captures = data.captures || [];
    captures.unshift(capture);

    const maxRec = settings?.maxRecords || DEFAULT_SETTINGS.maxRecords;
    if (captures.length > maxRec) {
      captures.length = maxRec;
    }
    await chrome.storage.local.set({ captures });

    if (settings?.notifyOnSuccess !== false) {
      showNotification("元素已捕捉", elementData.tag + (elementData.id ? "#" + elementData.id : ""));
    }

    // 同步转发给本地 RPA 设计器
    forwardElementToDesigner(elementData, tab);
  } catch (err) {
    console.error("[广东灵智RPA-网页捕捉器] 保存元素数据失败:", err);
  }
}

// ==================== 工具函数 ====================

async function getActiveTab() {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  return tab;
}

function showNotification(title, message) {
  try {
    chrome.notifications.create({
      type: "basic",
      iconUrl: "icons/icon48.png",
      title,
      message: message || "",
    });
  } catch (e) {
    // notifications 权限问题时静默
  }
}

// ==================== 执行通道：设计器→扩展执行网页动作（点击/输入/提取等） ====================
// 设计器把待执行命令放在 /exec 长轮询响应里，本扩展拉到后通过 chrome.tabs.sendMessage 转发给
// 目标标签页内常驻的 content.js 执行；content.js 真正在页面里操作 DOM，结果经 /exec-result 回传设计器。
// （参考 K-RPA 的做法：动作逻辑放在 content 里，而不是靠 executeScript({func}) 临时注入，
//   临时注入的函数拿不到页面内依赖、且作用域是 isolated world，容易执行失败。）

async function postExecToContent(command) {
  try {
    const tab = await getActiveTab();
    if (!tab || !tab.id) return { ok: false, error: "无法获取当前标签页" };
    const result = await chrome.tabs.sendMessage(tab.id, {
      type: "rpa-exec",
      command,
    });
    if (result && typeof result === "object") return result;
    return { ok: false, error: "扩展执行无返回" };
  } catch (e) {
    // 目标页面没有加载 content script（如 chrome:// 页面、或未刷新扩展）时会进这里
    const msg = (e && e.message) || String(e);
    if (msg.includes("Receiving end does not exist") || msg.includes("Could not establish connection")) {
      return { ok: false, error: "目标页面未加载 RPA 内容脚本：请刷新该网页标签页，或确认扩展已重新加载" };
    }
    return { ok: false, error: msg };
  }
}

// 执行通道命令分发：close/screenshot 由 background 直接处理，其它动作转发给页面 content 执行
async function handleExecCommand(command) {
  try {
    if (command.action === "close") {
      const tab = await getActiveTab();
      if (tab && tab.id) {
        await chrome.tabs.remove(tab.id);
        return { ok: true, data: "已关闭当前标签页" };
      }
      return { ok: false, error: "无法获取当前标签页" };
    }
    if (command.action === "screenshot") {
      try {
        const tab = await getActiveTab();
        const dataUrl = await chrome.tabs.captureVisibleTab(tab.windowId, { format: "png" });
        return { ok: true, data: dataUrl };
      } catch (e) {
        return { ok: false, error: "截图失败: " + (e.message || e) };
      }
    }
    return await postExecToContent(command);
  } catch (e) {
    return { ok: false, error: (e && e.message) || String(e) };
  }
}

// 执行通道长轮询：设计器把待执行命令放在 /exec 响应里，扩展拉到后转发给页面 content 执行，
// 再把结果 POST 回设计器的 /exec-result。
let _execPollingStarted = false;
function startExecPolling() {
  if (_execPollingStarted) return;
  _execPollingStarted = true;
  (async function poll() {
    try {
      const res = await fetch(`${DESIGNER_URL}/exec`, { cache: "no-store" });
      const data = await res.json();
      if (data && data.action === "run" && data.command) {
        const result = await handleExecCommand(data.command);
        await fetch(`${DESIGNER_URL}/exec-result`, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(result),
        });
      }
    } catch (e) {
      // 设计器未启动或网络错误 —— 静默重试
    }
    setTimeout(poll, 1500);
  })();
}

// ==================== MV3 Service Worker 保活 ====================
// Manifest V3 的 service worker 空闲后会被浏览器回收，导致长轮询停止，
// 表现为「设计器点不动网页 / 拾取无响应」。用 chrome.alarms 周期性唤醒并确保轮询在跑。
function ensurePolling() {
  startDesignerPolling();
  startExecPolling();
}

try {
  chrome.alarms.create("rpa-keepalive", { periodInMinutes: 0.5 });
  chrome.alarms.onAlarm.addListener((alarm) => {
    if (alarm && alarm.name === "rpa-keepalive") ensurePolling();
  });
} catch (e) {
  // alarms 权限缺失时忽略（需在 manifest 中声明 "alarms"）
}

// service worker 每次被唤醒/启动时都确保轮询处于运行状态
chrome.runtime.onStartup.addListener(ensurePolling);

// ==================== 启动（位于所有声明之后，避免 let 的 TDZ） ====================
// service worker 首次加载时立即拉起轮询；之后由 onStartup / onInstalled / alarms 负责恢复。
ensurePolling();
