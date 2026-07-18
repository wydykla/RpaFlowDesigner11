/**
 * capture-content.js - 页面内容提取脚本（被 saveCapture 通过 executeScript 注入执行）
 * 执行完毕后 return 结果回传给 background。与常驻的 content.js（执行 RPA 动作）分开，互不干扰。
 */

(function () {
  // ==================== 提取元数据 ====================

  function extractMetadata() {
    const meta = {};

    // 基础 meta 标签
    const metaTags = document.querySelectorAll("meta");
    metaTags.forEach((tag) => {
      const name =
        tag.getAttribute("name") || tag.getAttribute("property") || "";
      const content = tag.getAttribute("content") || "";
      if (name && content) {
        meta[name] = content;
      }
    });

    // 常用字段整理
    const result = {
      title: document.title || "",
      description: meta["description"] || meta["og:description"] || "",
      keywords: meta["keywords"] || "",
      author: meta["author"] || "",
      canonical:
        document.querySelector('link[rel="canonical"]')?.href || "",
      ogTitle: meta["og:title"] || "",
      ogImage: meta["og:image"] || "",
      ogUrl: meta["og:url"] || "",
      ogType: meta["og:type"] || "",
      ogSiteName: meta["og:site_name"] || "",
      twitterCard: meta["twitter:card"] || "",
      twitterTitle: meta["twitter:title"] || "",
      twitterDescription: meta["twitter:description"] || "",
      twitterImage: meta["twitter:image"] || "",
      charset: document.characterSet || "UTF-8",
      language: document.documentElement.lang || "",
      allMeta: meta,
    };

    return result;
  }

  // ==================== 提取正文文本 ====================

  function extractText() {
    // 优先尝试 Readability 风格的正文提取
    // 1. 尝试常见的文章容器
    const articleSelectors = [
      "article",
      '[role="main"]',
      "main",
      ".article-content",
      ".post-content",
      ".entry-content",
      ".article-body",
      "#article",
      "#content",
      ".content",
    ];

    let articleEl = null;
    for (const sel of articleSelectors) {
      const el = document.querySelector(sel);
      if (el && el.innerText.trim().length > 200) {
        articleEl = el;
        break;
      }
    }

    // 2. 退而求其次：整个 body（去掉 script/style）
    if (!articleEl) {
      articleEl = document.body.cloneNode(true);
      articleEl
        .querySelectorAll("script, style, noscript, iframe, svg")
        .forEach((el) => el.remove());
    }

    // 3. 清理文本
    let text = articleEl.innerText || "";
    text = text
      .replace(/\n{3,}/g, "\n\n")  // 多个空行合并
      .replace(/[ \t]+/g, " ")      // 连续空格合并
      .trim();

    return text;
  }

  // ==================== 提取 HTML ====================

  function extractHtml() {
    // 尝试获取文章主体 HTML，避免整页太大
    const articleSelectors = [
      "article",
      '[role="main"]',
      "main",
      ".article-content",
      ".post-content",
      ".entry-content",
    ];

    for (const sel of articleSelectors) {
      const el = document.querySelector(sel);
      if (el) {
        return el.outerHTML;
      }
    }

    // 退而求其次：整个 body
    return document.body.outerHTML;
  }

  // ==================== 提取链接 ====================

  function extractLinks() {
    const links = [];
    const seen = new Set();
    const anchorEls = document.querySelectorAll("a[href]");

    anchorEls.forEach((a) => {
      const href = a.href;
      if (!href || seen.has(href)) return;
      seen.add(href);

      const link = {
        url: href,
        text: (a.innerText || a.title || "").trim(),
        rel: a.rel || "",
        target: a.target || "",
      };
      links.push(link);
    });

    return links;
  }

  // ==================== 提取图片 ====================

  function extractImages() {
    const images = [];
    const seen = new Set();
    const imgEls = document.querySelectorAll("img[src]");

    imgEls.forEach((img) => {
      const src = img.src;
      if (!src || seen.has(src)) return;
      seen.add(src);

      images.push({
        src,
        alt: img.alt || "",
        width: img.naturalWidth || img.width || 0,
        height: img.naturalHeight || img.height || 0,
      });
    });

    return images;
  }

  // ==================== 提取结构化数据 ====================

  function extractStructuredData() {
    const structured = [];

    // JSON-LD
    const jsonLdEls = document.querySelectorAll(
      'script[type="application/ld+json"]'
    );
    jsonLdEls.forEach((el) => {
      try {
        const data = JSON.parse(el.textContent);
        structured.push({ type: "json-ld", data });
      } catch (e) {
        // 解析失败跳过
      }
    });

    // Microdata
    const microItems = document.querySelectorAll("[itemscope]");
    microItems.forEach((item) => {
      const itemType = item.getAttribute("itemtype") || "";
      const props = {};
      item.querySelectorAll("[itemprop]").forEach((prop) => {
        const name = prop.getAttribute("itemprop");
        const value =
          prop.getAttribute("content") ||
          prop.getAttribute("href") ||
          prop.getAttribute("src") ||
          prop.innerText.trim();
        if (name && value) props[name] = value;
      });
      if (Object.keys(props).length > 0) {
        structured.push({ type: "microdata", itemType, properties: props });
      }
    });

    return structured;
  }

  // ==================== 组装结果 ====================

  const result = {
    metadata: extractMetadata(),
    text: extractText(),
    html: extractHtml(),
    links: extractLinks(),
    images: extractImages(),
    structuredData: extractStructuredData(),
  };

  return result;
})();
