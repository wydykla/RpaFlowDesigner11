/**
 * options.js - 设置页面逻辑
 */

const DEFAULTS = {
  captureMode: "all",
  maxRecords: 200,
  exportFormat: "json",
  autoCopy: false,
  notifyOnSuccess: true,
};

const $ = (sel) => document.querySelector(sel);

// ==================== 初始化 ====================
document.addEventListener("DOMContentLoaded", async () => {
  await loadSettings();
  await loadDataStats();
  bindEvents();
});

// ==================== 加载设置 ====================
async function loadSettings() {
  const { settings } = await chrome.runtime.sendMessage({ action: "getSettings" });
  const s = settings || DEFAULTS;

  $("#captureMode").value = s.captureMode || DEFAULTS.captureMode;
  $("#maxRecords").value = s.maxRecords || DEFAULTS.maxRecords;
  $("#exportFormat").value = s.exportFormat || DEFAULTS.exportFormat;
  $("#notifyOnSuccess").checked = s.notifyOnSuccess !== false;
}

// ==================== 加载数据统计 ====================
async function loadDataStats() {
  const data = await chrome.storage.local.get("captures");

  const captures = data.captures || [];
  $("#totalRecords").textContent = captures.length;

  // 估算存储大小
  const size = new Blob([JSON.stringify(captures)]).size;
  const sizeStr =
    size < 1024
      ? `${size} B`
      : size < 1024 * 1024
      ? `${(size / 1024).toFixed(1)} KB`
      : `${(size / 1024 / 1024).toFixed(1)} MB`;
  $("#storageUsed").textContent = sizeStr;
}

// ==================== 事件绑定 ====================
function bindEvents() {
  $("#btnSave").addEventListener("click", handleSave);
  $("#btnReset").addEventListener("click", handleReset);
  $("#btnClearAll").addEventListener("click", handleClearAll);
}

// ==================== 保存 ====================
async function handleSave() {
  const settings = {
    captureMode: $("#captureMode").value,
    maxRecords: parseInt($("#maxRecords").value, 10) || DEFAULTS.maxRecords,
    exportFormat: $("#exportFormat").value,
    autoCopy: false,
    notifyOnSuccess: $("#notifyOnSuccess").checked,
  };

  await chrome.runtime.sendMessage({ action: "saveSettings", settings });
  showToast("设置已保存");
}

// ==================== 恢复默认 ====================
async function handleReset() {
  if (!confirm("确定恢复所有设置为默认值？")) return;

  await chrome.runtime.sendMessage({ action: "saveSettings", settings: DEFAULTS });
  await loadSettings();
  showToast("已恢复默认设置");
}

// ==================== 清空数据 ====================
async function handleClearAll() {
  const { captures } = await chrome.storage.local.get("captures");
  const count = (captures || []).length;
  if (count === 0) {
    showToast("没有可清空的记录");
    return;
  }

  if (!confirm(`确定要清空全部 ${count} 条捕捉记录？\n\n此操作不可撤销！`)) return;

  await chrome.runtime.sendMessage({ action: "clearAll" });
  await loadDataStats();
  showToast("已清空全部记录");
}

// ==================== Toast ====================
function showToast(message) {
  const toast = $("#toast");
  toast.textContent = message;
  toast.style.display = "block";
  setTimeout(() => {
    toast.style.display = "none";
  }, 2000);
}
