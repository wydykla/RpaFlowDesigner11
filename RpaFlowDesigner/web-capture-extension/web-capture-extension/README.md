# 广东灵智RPA-网页捕捉器 - Chrome 浏览器扩展

一键捕捉网页内容：正文文本、HTML 源码、页面截图、元数据，支持导出为 JSON / Markdown。

## 功能

- **多种捕捉模式**：全部内容、仅正文、仅 HTML、仅截图、仅元数据
- **智能正文提取**：自动识别 `<article>`、`<main>` 等语义标签，提取干净的正文文本
- **完整元数据**：Open Graph、Twitter Card、JSON-LD 结构化数据、Microdata
- **页面截图**：一键截取可视区域
- **右键菜单**：在页面上右键即可快速捕捉
- **快捷键**：
  - `Ctrl+Shift+S` — 捕捉当前页面（默认模式）
  - `Ctrl+Shift+X` — 截取可视区域
- **搜索 & 管理**：在弹窗中搜索历史记录，查看详情，删除单条或清空全部
- **导出**：批量导出为 JSON 或 Markdown
- **选中文本捕捉**：右键选中文字即可快速保存
- **网页元素选择器**：鼠标划过高亮元素，点击捕捉元素的标签/属性/CSS/尺寸/位置/子元素

## 安装方法

1. 打开 Chrome 浏览器，地址栏输入 `chrome://extensions/`
2. 右上角打开「开发者模式」开关
3. 点击「加载已解压的扩展程序」
4. 选择 `web-capture-extension` 文件夹
5. 扩展图标出现在工具栏，开始使用

> 也适用于 Edge、Arc、Brave 等 Chromium 内核浏览器。

## 文件结构

```
web-capture-extension/
├── manifest.json      # 扩展配置（Manifest V3）
├── background.js      # Service Worker（后台逻辑）
├── content.js         # 内容脚本（页面数据提取）
├── element-picker.js  # 元素选择器（hover 高亮 + 点击捕捉）
├── popup.html         # 弹窗界面
├── popup.css          # 弹窗样式
├── popup.js           # 弹窗交互逻辑
├── options.html       # 设置页面
├── options.css        # 设置页样式
├── options.js         # 设置页逻辑
├── icons/             # 扩展图标（16/48/128px PNG）
│   ├── icon16.png
│   ├── icon48.png
│   ├── icon128.png
│   └── generate_icons.py   # 图标生成脚本（可选）
└── README.md
```

## 使用说明

### 基本使用

1. 点击工具栏的扩展图标，弹出操作面板
2. 选择捕捉模式（全部 / 正文 / HTML / 截图）
3. 点击「捕捉当前页面」
4. 捕捉完成后，记录出现在列表中
5. 点击任意记录查看详情

### 右键菜单

在任意网页上右键，选择「捕捉页面 - xxx」即可快速捕捉，无需打开弹窗。

选中文字后右键，可选择「捕捉选中文字」保存选中的内容。

### 导出

- **单条导出**：在详情弹窗中点击「导出」
- **批量导出**：在弹窗底部点击「导出全部」
- 格式在设置页中切换（JSON / Markdown）

### 设置

点击弹窗右上角的齿轮图标进入设置页：
- 默认捕捉模式
- 最大记录数（超出自动删旧）
- 导出格式
- 捕捉成功通知
- 查看存储占用、清空数据

## 技术说明

- **Manifest V3**：使用 Service Worker 作为后台，符合最新 Chrome 扩展规范
- **数据存储**：使用 `chrome.storage.local`，所有数据存在本地，不上传任何服务器
- **内容提取**：content.js 通过 DOM API 提取页面数据，支持 JSON-LD 和 Microdata 结构化数据解析
- **截图**：使用 `chrome.tabs.captureVisibleTab` API 截取可视区域

## 权限说明

| 权限 | 用途 |
|------|------|
| `activeTab` | 获取当前标签页信息 |
| `storage` | 本地存储捕捉记录和设置 |
| `contextMenus` | 右键菜单功能 |
| `tabs` | 获取标签页 URL 和标题 |
| `scripting` | 注入 content.js 提取页面内容 |
| `notifications` | 捕捉成功通知 |
| `<all_urls>` | 在任意网页上执行捕捉 |
