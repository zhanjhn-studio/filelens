import { rawUrl } from './api.js';
import { resolveLocalHref } from './util.js';

const scriptPromises = new Map();

export function ensureScript(src, isReady) {
  if (typeof isReady === 'function' && isReady()) return Promise.resolve();
  if (scriptPromises.has(src)) return scriptPromises.get(src);
  const promise = new Promise((resolve, reject) => {
    const existing = document.querySelector(`script[src="${src}"]`);
    if (existing) {
      existing.addEventListener('load', () => resolve(), { once: true });
      existing.addEventListener('error', () => reject(new Error(`无法加载 ${src}`)), { once: true });
      return;
    }
    const script = document.createElement('script');
    script.src = src;
    script.async = true;
    script.addEventListener('load', () => resolve(), { once: true });
    script.addEventListener('error', () => reject(new Error(`无法加载 ${src}`)), { once: true });
    document.head.appendChild(script);
  });
  scriptPromises.set(src, promise);
  return promise;
}

const SHADOW_BASE = `
  :host { all: initial; display: block; }
  *, *::before, *::after { box-sizing: border-box; }
  html, body { margin: 0; }
  body {
    font-family: "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", "Microsoft YaHei", system-ui, sans-serif;
    font-size: 14px;
    line-height: 1.75;
    color: #293027;
    background: transparent;
    overflow-wrap: anywhere;
  }
  img, video, canvas, svg { max-width: 100%; height: auto; }
  table { border-collapse: collapse; max-width: 100%; }
  th, td { border: 1px solid #d8d4c7; padding: 6px 9px; vertical-align: top; }
  th { background: #f0ede3; font-weight: 600; }
  a { color: #2e633e; }
  h1, h2, h3, h4 { color: #1e241c; line-height: 1.35; margin: 1.3em 0 .55em; }
  h1 { font-size: 1.65em; } h2 { font-size: 1.36em; } h3 { font-size: 1.14em; }
  p { margin: .8em 0; }
  pre { max-width: 100%; overflow-x: auto; background: #171b16; color: #d7ddcf; padding: 12px 14px; border-radius: 6px; font-family: "Cascadia Code", Consolas, monospace; font-size: .82em; }
  code { font-family: "Cascadia Code", Consolas, monospace; }
  blockquote { margin: 1em 0; padding: .3em 0 .3em 1em; border-left: 3px solid #a9bb8b; color: #5c6654; }
  hr { border: 0; border-top: 1px solid #ddd9cc; margin: 1.8em 0; }
  ul, ol { padding-left: 1.4em; }
  .fl-remote-placeholder {
    display: inline-flex; align-items: center; justify-content: center;
    min-width: 120px; min-height: 44px; padding: 9px 12px;
    border: 1px dashed #c9bfa6; border-radius: 5px;
    background: #f8f2e4; color: #92784a;
    font-size: 11px; text-decoration: none;
  }
`;

/**
 * Rewrites local resources to the user's private raw-file endpoint and removes
 * active/networked content before it is placed into a closed shadow root.
 */
export function prepareHtml(html, baseDir, { allowRemote = false } = {}) {
  const parser = new DOMParser();
  const doc = parser.parseFromString(String(html || ''), 'text/html');
  let blockedRemote = 0;
  let blockedStyles = 0;

  doc.querySelectorAll('script, iframe, object, embed, base, meta[http-equiv="refresh"], applet, frame, frameset').forEach((node) => node.remove());
  doc.querySelectorAll('form').forEach((form) => {
    form.removeAttribute('action');
    form.removeAttribute('method');
    form.addEventListener('submit', (event) => event.preventDefault());
  });

  const localRaw = (value) => {
    const resolved = resolveLocalHref(baseDir, value);
    return resolved ? rawUrl(resolved) : null;
  };

  doc.querySelectorAll('img, video, audio, source').forEach((node) => {
    const src = node.getAttribute('src');
    if (!src) return;
    if (/^data:/i.test(src) || /^blob:/i.test(src)) return;
    if (/^https?:/i.test(src) || /^\/\//.test(src)) {
      if (!allowRemote) {
        blockedRemote += 1;
        node.setAttribute('data-fl-blocked-src', src);
        node.removeAttribute('src');
        if (node.tagName === 'IMG') {
          node.setAttribute('alt', node.getAttribute('alt') || '远程图片已拦截');
          node.classList.add('fl-remote-placeholder');
        }
      } else {
        node.setAttribute('referrerpolicy', 'no-referrer');
      }
      return;
    }
    const replacement = localRaw(src);
    if (replacement) node.setAttribute('src', replacement);
  });

  doc.querySelectorAll('img[srcset], source[srcset]').forEach((node) => node.removeAttribute('srcset'));

  doc.querySelectorAll('link[rel~="stylesheet"]').forEach((node) => {
    node.remove();
    blockedStyles += 1;
  });

  doc.querySelectorAll('a[href]').forEach((node) => {
    const href = node.getAttribute('href') || '';
    if (/^https?:/i.test(href)) {
      node.setAttribute('target', '_blank');
      node.setAttribute('rel', 'noopener noreferrer');
    } else if (!href.startsWith('#') && !/^mailto:/i.test(href)) {
      const replacement = localRaw(href);
      if (replacement) {
        node.setAttribute('href', replacement);
        node.setAttribute('target', '_blank');
        node.setAttribute('rel', 'noopener noreferrer');
      } else {
        node.removeAttribute('href');
      }
    }
  });

  let styleText = [...doc.querySelectorAll('style')].map((style) => style.textContent || '').join('\n');
  doc.querySelectorAll('style').forEach((style) => style.remove());
  if (styleText) {
    styleText = styleText
      .replace(/@import[\s\S]*?;/gi, '')
      .replace(/url\(\s*(['"]?)(?:https?:)?\/\/[\s\S]*?\1\s*\)/gi, 'none')
      .replace(/url\(\s*(['"]?)([^)'"]+)\1\s*\)/gi, (match, quote, resource) => {
        if (!resource || resource.startsWith('data:') || resource.startsWith('blob:') || resource.startsWith('#')) return match;
        const local = resolveLocalHref(baseDir, resource);
        return local ? `url("${rawUrl(local)}")` : match;
      })
      .replace(/\b(?:html|body|:root)\b/g, '.fl-shadow-body')
      .replace(/<\/style/gi, '<\\/style');
  }

  let safe = doc.body ? doc.body.innerHTML : '';
  if (window.DOMPurify) {
    safe = window.DOMPurify.sanitize(safe, {
      FORBID_TAGS: ['script', 'iframe', 'object', 'embed', 'form', 'base', 'link', 'meta'],
      FORBID_ATTR: ['srcdoc', 'formaction', 'action', 'onerror', 'onload'],
      ALLOW_DATA_ATTR: true,
      ADD_ATTR: ['target', 'rel', 'referrerpolicy'],
    });
  }
  const bodyStyle = doc.body?.getAttribute('style') || '';
  return { html: safe, styleText, bodyStyle, blockedRemote, blockedStyles };
}

export function mountShadow(host, bodyHtml, { css = '', baseDir = '', allowRemote = false } = {}) {
  const prepared = prepareHtml(bodyHtml, baseDir, { allowRemote });
  const root = host.shadowRoot || host.attachShadow({ mode: 'open' });
  const inlineBody = prepared.bodyStyle
    ? ` style="${String(prepared.bodyStyle).replace(/"/g, '&quot;')}"`
    : '';
  root.innerHTML = `<style>${SHADOW_BASE}${css || ''}${prepared.styleText || ''}</style><div class="fl-shadow-body"${inlineBody}>${prepared.html}</div>`;
  return { root, ...prepared };
}

export function escapeForHtml(value) {
  return String(value ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

export function stageTopbar({ icon, title, note = '', actions = '', className = '' }) {
  return `<div class="viewer-topbar ${className}">
    <span class="tb-title">${icon ? `<svg class="icon"><use href="#i-${icon}"></use></svg>` : ''}${title}</span>
    <span class="tb-spacer"></span>
    ${note ? `<span class="tb-note">${note}</span>` : ''}
    ${actions}
  </div>`;
}

export function tbButton({ action, icon, label = '', title = '', active = false, className = '' }) {
  return `<button class="tb-btn ${active ? 'is-active' : ''} ${className}" data-tb="${action}" title="${title || label}">
    ${icon ? `<svg class="icon"><use href="#i-${icon}"></use></svg>` : ''}${label ? `<span>${label}</span>` : ''}
  </button>`;
}

export function setBusy(host, busy) {
  const existing = host.querySelector('.fl-busy');
  if (busy && !existing) {
    const overlay = document.createElement('div');
    overlay.className = 'archive-loading fl-busy';
    overlay.innerHTML = '<div class="loading-orb"><svg class="icon"><use href="#i-file"></use></svg></div><span>正在处理…</span>';
    host.appendChild(overlay);
  } else if (!busy && existing) {
    existing.remove();
  }
}
