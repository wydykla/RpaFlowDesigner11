/**
 * popup.js - 弹窗交互逻辑
 */

// ==================== 状态 ====================
let currentMode = "all";
let allCaptures = [];
let currentDetail = null;

// ==================== DOM ====================
const $ = (sel) => document.querySelector(sel);
const $$ = (sel) => document.querySelectorAll(sel);

// ==================== 初始化 ====================
document.addEventListener("DOMContentLoaded", async () => {
  // 加载默认捕捉模式
  const { settings } = await chrome.runtime.sendMessage({ action: "getSettings" });
  if (settings) {
    currentMode = settings.captureMode || "all";
    updateModeTabs();
    updateCaptureButton();
  }

  // 加载捕捉列表
  await loadCaptures();

  // 绑定事件
  bindEvents();

  // 监听元素捕捉完成消息
  chrome.runtime.onMessage.addListener((msg) => {
    if (msg.action === "elementCaptured" || msg.action === "elementPickerCancelled") {
      loadCaptures();
      showToast(msg.action === "elementCaptured" ? "元素已捕捉" : "已取消");
    }
  });
});

// ==================== 事件绑定 ====================
function bindEvents() {
  // 模式切换
  $$(".mode-tab").forEach((tab) => {
    tab.addEventListener("click", () => {
      currentMode = tab.dataset.mode;
      updateModeTabs();
      updateCaptureButton();
    });
  });

  // 捕捉按钮
  $("#btnCapture").addEventListener("click", handleCapture);

  // 设置按钮
  $("#btnSettings").addEventListener("click", () => {
    chrome.runtime.openOptionsPage();
  });

  // 搜索
  $("#searchInput").addEventListener("input", (e) => {
    renderCaptures(filterCaptures(e.target.value));
  });

  // 导出全部
  $("#btnExportAll").addEventListener("click", handleExportAll);

  // 清空
  $("#btnClearAll").addEventListener("click", handleClearAll);

  // 弹窗关闭
  $("#btnCloseModal").addEventListener("click", closeModal);
  $("#detailModal").addEventListener("click", (e) => {
    if (e.target === $("#detailModal")) closeModal();
  });

  // 弹窗操作
  $("#btnCopyText").addEventListener("click", handleCopyText);
  $("#btnExportOne").addEventListener("click", handleExportOne);
  $("#btnDeleteOne").addEventListener("click", handleDeleteOne);
}

// ==================== 捕捉逻辑 ====================
async function handleCapture() {
  // 元素模式：激活选择器，等用户在页面上操作
  if (currentMode === "element") {
    try {
      await chrome.runtime.sendMessage({ action: "activatePicker" });
      showToast("移动鼠标浏览元素，点击捕捉，Esc 取消");
      window.close(); // 关闭弹窗让用户看到页面
    } catch (err) {
      showToast("激活失败: " + err.message, true);
    }
    return;
  }

  const btn = $("#btnCapture");
  btn.disabled = true;
  const originalText = btn.querySelector("span").textContent;
  btn.querySelector("span").textContent = "捕捉中...";

  try {
    const result = await chrome.runtime.sendMessage({
      action: "capture",
      mode: currentMode,
    });

    if (result.error) {
      showToast("捕捉失败: " + result.error, true);
    } else {
      showToast("捕捉成功");
      await loadCaptures();
    }
  } catch (err) {
    showToast("捕捉失败: " + err.message, true);
  } finally {
    btn.disabled = false;
    btn.querySelector("span").textContent = originalText;
  }
}

// ==================== 列表加载 ====================
async function loadCaptures() {
  const { captures } = await chrome.runtime.sendMessage({ action: "getCaptures" });
  allCaptures = captures || [];
  renderCaptures(allCaptures);
  updateRecordCount();
}

function filterCaptures(query) {
  if (!query.trim()) return allCaptures;
  const q = query.toLowerCase();
  return allCaptures.filter(
    (c) =>
      (c.title || "").toLowerCase().includes(q) ||
      (c.url || "").toLowerCase().includes(q) ||
      (c.text || "").toLowerCase().includes(q) ||
      (c.element?.tag || "").toLowerCase().includes(q) ||
      (c.element?.text || "").toLowerCase().includes(q)
  );
}

function renderCaptures(list) {
  const container = $("#captureList");

  if (list.length === 0) {
    container.innerHTML = `
      <div class="empty-state">
        <svg width="40" height="40" viewBox="0 0 24 24" fill="none" opacity="0.3">
          <path d="M5 7h3l2-2h4l2 2h3v12H5z" stroke="currentColor" stroke-width="1.5"/>
          <circle cx="12" cy="13" r="3.5" stroke="currentColor" stroke-width="1.5"/>
        </svg>
        <p>${allCaptures.length === 0 ? "还没有捕捉记录" : "没有匹配的结果"}</p>
        <p class="hint">${allCaptures.length === 0 ? "点击上方按钮开始捕捉" : "试试其他关键词"}</p>
      </div>
    `;
    return;
  }

  container.innerHTML = list
    .map((c) => {
      const date = formatDate(c.capturedAt);
      const domain = extractDomain(c.url);
      return `
        <div class="capture-item" data-id="${c.id}">
          <div class="capture-item-title">${escapeHtml(c.title || "无标题")}</div>
          <div class="capture-item-url">${escapeHtml(domain)}</div>
          <div class="capture-item-meta">
            <span class="mode-badge ${c.mode}">${modeLabel(c.mode)}</span>
            <span class="capture-item-date">${date}</span>
          </div>
        </div>
      `;
    })
    .join("");

  // 绑定点击查看详情
  $$(".capture-item").forEach((item) => {
    item.addEventListener("click", () => {
      const capture = allCaptures.find((c) => c.id === item.dataset.id);
      if (capture) openDetail(capture);
    });
  });
}

// ==================== 详情弹窗 ====================
function openDetail(capture) {
  currentDetail = capture;
  $("#modalTitle").textContent = capture.title || "无标题";
  $("#modalUrl").textContent = extractDomain(capture.url);
  $("#modalUrl").href = capture.url;
  $("#modalDate").textContent = formatDate(capture.capturedAt);
  $("#modalMode").textContent = modeLabel(capture.mode);

  const body = $("#modalContent");
  let html = "";

  // 元数据
  if (capture.metadata) {
    const m = capture.metadata;
    if (m.description) {
      html += `<div class="section-title">页面描述</div>`;
      html += `<div>${escapeHtml(m.description)}</div>`;
    }
  }

  // 截图
  if (capture.screenshot) {
    html += `<div class="section-title">截图</div>`;
    html += `<img src="${capture.screenshot}" alt="screenshot" />`;
  }

  // 正文
  if (capture.text) {
    html += `<div class="section-title">正文内容</div>`;
    html += `<div>${escapeHtml(capture.text.slice(0, 5000))}${
      capture.text.length > 5000 ? "\n\n... (已截断，导出查看完整内容)" : ""
    }</div>`;
  }

  // HTML 源码
  if (capture.html) {
    html += `<div class="section-title">HTML 源码</div>`;
    const truncatedHtml =
      capture.html.length > 3000
        ? capture.html.slice(0, 3000) + "\n... (已截断)"
        : capture.html;
    html += `<pre>${escapeHtml(truncatedHtml)}</pre>`;
  }

  // 链接
  if (capture.links && capture.links.length > 0) {
    html += `<div class="section-title">链接 (${capture.links.length})</div>`;
    const topLinks = capture.links.slice(0, 20);
    html += `<pre>${escapeHtml(topLinks.map((l) => l.url).join("\n"))}</pre>`;
    if (capture.links.length > 20) {
      html += `<div style="color:var(--text-tertiary);font-size:11px;">...还有 ${capture.links.length - 20} 条</div>`;
    }
  }

  // 结构化数据
  if (capture.structuredData && capture.structuredData.length > 0) {
    html += `<div class="section-title">结构化数据 (${capture.structuredData.length})</div>`;
    html += `<pre>${escapeHtml(JSON.stringify(capture.structuredData, null, 2).slice(0, 2000))}</pre>`;
  }

  // 元素捕捉详细展示
  if (capture.element) {
    const el = capture.element;
    html += `<div class="section-title">元素标签</div>`;
    html += `<div style="font-family:monospace;font-size:14px;color:var(--accent);font-weight:500;">`;
    html += `&lt;<span style="color:#1D9E75;">${escapeHtml(el.tag)}</span>`;
    if (el.id) html += ` <span style="color:#EF9F27;">id</span>=<span style="color:#D4537E;">"${escapeHtml(el.id)}"</span>`;
    if (el.className) html += ` <span style="color:#EF9F27;">class</span>=<span style="color:#D4537E;">"${escapeHtml(el.className)}"</span>`;
    html += `&gt;</div>`;

    // 属性
    if (el.attributes && Object.keys(el.attributes).length > 0) {
      html += `<div class="section-title">所有属性</div>`;
      html += `<pre>${escapeHtml(JSON.stringify(el.attributes, null, 2))}</pre>`;
    }

    // 尺寸位置
    if (el.rect) {
      html += `<div class="section-title">尺寸 & 位置</div>`;
      html += `<div style="display:grid;grid-template-columns:repeat(4,1fr);gap:6px;">`;
      const dims = [
        { label: "宽", val: el.rect.width + "px" },
        { label: "高", val: el.rect.height + "px" },
        { label: "X", val: el.rect.x + "px" },
        { label: "Y", val: el.rect.y + "px" },
      ];
      dims.forEach((d) => {
        html += `<div style="background:var(--bg-secondary);padding:6px 8px;border-radius:6px;text-align:center;">
          <div style="font-size:11px;color:var(--text-tertiary);">${d.label}</div>
          <div style="font-size:13px;font-weight:500;">${escapeHtml(d.val)}</div>
        </div>`;
      });
      html += `</div>`;
    }

    // CSS 样式
    if (el.styles && Object.keys(el.styles).length > 0) {
      html += `<div class="section-title">计算样式 (${Object.keys(el.styles).length})</div>`;
      html += `<pre>${escapeHtml(JSON.stringify(el.styles, null, 2).slice(0, 3000))}</pre>`;
    }

    // XPath
    if (el.xpath) {
      html += `<div class="section-title">XPath</div>`;
      html += `<pre>${escapeHtml(el.xpath)}</pre>`;
    }

    // 文本内容
    if (el.text) {
      html += `<div class="section-title">文本内容</div>`;
      html += `<div>${escapeHtml(el.text.slice(0, 3000))}</div>`;
    }

    // HTML 源码
    if (el.html) {
      html += `<div class="section-title">元素 HTML</div>`;
      html += `<pre>${escapeHtml(el.html).slice(0, 4000)}</pre>`;
    }

    // 子元素
    if (el.children && el.children.length > 0) {
      html += `<div class="section-title">子元素 (${el.childCount} 个)</div>`;
      html += `<pre>${escapeHtml(JSON.stringify(el.children, null, 2).slice(0, 2000))}</pre>`;
    }
  }

  body.innerHTML = html || "<div style='color:var(--text-tertiary);'>无内容</div>";
  $("#detailModal").style.display = "flex";
}

function closeModal() {
  $("#detailModal").style.display = "none";
  currentDetail = null;
}

// ==================== 操作 ====================
async function handleCopyText() {
  if (currentDetail?.element) {
    // 元素模式：复制元素 HTML
    try {
      await navigator.clipboard.writeText(currentDetail.element.html || currentDetail.element.text || "");
      showToast("元素 HTML 已复制");
    } catch (e) {
      showToast("复制失败");
    }
    return;
  }
  if (!currentDetail?.text) {
    showToast("无可复制的文本");
    return;
  }
  try {
    await navigator.clipboard.writeText(currentDetail.text);
    showToast("已复制到剪贴板");
  } catch (e) {
    showToast("复制失败");
  }
}

function handleExportOne() {
  if (!currentDetail) return;
  exportCaptures([currentDetail]);
}

async function handleDeleteOne() {
  if (!currentDetail) return;
  await chrome.runtime.sendMessage({
    action: "deleteCapture",
    id: currentDetail.id,
  });
  closeModal();
  await loadCaptures();
  showToast("已删除");
}

async function handleExportAll() {
  if (allCaptures.length === 0) {
    showToast("没有可导出的记录");
    return;
  }
  exportCaptures(allCaptures);
}

async function handleClearAll() {
  if (allCaptures.length === 0) return;
  if (!confirm(`确定要清空全部 ${allCaptures.length} 条记录？此操作不可撤销。`)) return;
  await chrome.runtime.sendMessage({ action: "clearAll" });
  await loadCaptures();
  showToast("已清空");
}

// ==================== 导出 ====================
function exportCaptures(captures) {
  const { settings } = window;
  const format = settings?.exportFormat || "json";

  if (format === "markdown") {
    exportMarkdown(captures);
  } else {
    exportJSON(captures);
  }
}

function exportJSON(captures) {
  const blob = new Blob([JSON.stringify(captures, null, 2)], {
    type: "application/json",
  });
  downloadBlob(blob, `captures_${getDateStr()}.json`);
  showToast(`已导出 ${captures.length} 条记录`);
}

function exportMarkdown(captures) {
  let md = `# 网页捕捉记录\n\n`;
  md += `> 导出时间: ${new Date().toLocaleString("zh-CN")}\n`;
  md += `> 共 ${captures.length} 条记录\n\n---\n\n`;

  captures.forEach((c, i) => {
    md += `## ${i + 1}. ${c.title || "无标题"}\n\n`;
    md += `- **URL**: ${c.url}\n`;
    md += `- **捕捉时间**: ${formatDate(c.capturedAt)}\n`;
    md += `- **模式**: ${modeLabel(c.mode)}\n`;

    if (c.metadata?.description) {
      md += `- **描述**: ${c.metadata.description}\n`;
    }

    if (c.text) {
      md += `\n### 正文\n\n${c.text.slice(0, 3000)}\n`;
      if (c.text.length > 3000) md += `\n... (已截断)\n`;
    }

    if (c.links && c.links.length > 0) {
      md += `\n### 链接\n\n`;
      c.links.slice(0, 30).forEach((l) => {
        md += `- [${l.text || l.url}](${l.url})\n`;
      });
    }

    md += `\n---\n\n`;
  });

  const blob = new Blob([md], { type: "text/markdown" });
  downloadBlob(blob, `captures_${getDateStr()}.md`);
  showToast(`已导出 ${captures.length} 条记录`);
}

function downloadBlob(blob, filename) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  a.click();
  URL.revokeObjectURL(url);
}

// ==================== 工具函数 ====================
function updateModeTabs() {
  $$(".mode-tab").forEach((tab) => {
    tab.classList.toggle("active", tab.dataset.mode === currentMode);
  });
}

function updateCaptureButton() {
  const span = $("#btnCapture span");
  const svg = $("#btnCapture svg");
  const btn = $("#btnCapture");

  if (currentMode === "element") {
    span.textContent = "选中网页元素";
    btn.style.background = "#1D9E75";
    // Replace icon to a crosshair/target icon
    svg.innerHTML =
      '<circle cx="12" cy="12" r="9" stroke="currentColor" stroke-width="1.8"/>' +
      '<circle cx="12" cy="12" r="4" stroke="currentColor" stroke-width="1.8"/>' +
      '<line x1="12" y1="2" x2="12" y2="6" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>' +
      '<line x1="12" y1="18" x2="12" y2="22" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>' +
      '<line x1="2" y1="12" x2="6" y2="12" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>' +
      '<line x1="18" y1="12" x2="22" y2="12" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>';
  } else {
    span.textContent = "捕捉当前页面";
    btn.style.background = "";
    svg.innerHTML =
      '<path d="M5 7h3l2-2h4l2 2h3v12H5z" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"/>' +
      '<circle cx="12" cy="13" r="3.5" stroke="currentColor" stroke-width="1.8"/>';
  }
}

function updateRecordCount() {
  $("#recordCount").textContent = `${allCaptures.length} 条记录`;
}

function modeLabel(mode) {
  const labels = {
    all: "全部",
    text: "正文",
    html: "HTML",
    screenshot: "截图",
    metadata: "元数据",
    selection: "选中文本",
    element: "元素",
  };
  return labels[mode] || mode;
}

function formatDate(iso) {
  const d = new Date(iso);
  const now = new Date();
  const diff = (now - d) / 1000;

  if (diff < 60) return "刚刚";
  if (diff < 3600) return `${Math.floor(diff / 60)} 分钟前`;
  if (diff < 86400) return `${Math.floor(diff / 3600)} 小时前`;
  if (diff < 604800) return `${Math.floor(diff / 86400)} 天前`;

  return d.toLocaleDateString("zh-CN", {
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  });
}

function extractDomain(url) {
  try {
    return new URL(url).hostname;
  } catch {
    return url || "";
  }
}

function getDateStr() {
  const d = new Date();
  return `${d.getFullYear()}${String(d.getMonth() + 1).padStart(2, "0")}${String(
    d.getDate()
  ).padStart(2, "0")}`;
}

function escapeHtml(str) {
  if (!str) return "";
  return str
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#039;");
}

function showToast(message, isError) {
  const toast = $("#toast");
  toast.textContent = message;
  toast.style.background = isError ? "#e24b4a" : "#1a1a2e";
  toast.style.display = "block";
  setTimeout(() => {
    toast.style.display = "none";
  }, 2200);
}

// 获取设置（用于导出格式判断）
chrome.runtime.sendMessage({ action: "getSettings" }).then(({ settings }) => {
  window.settings = settings;
});
