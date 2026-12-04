import { escapeHtml, formatBytes, icon } from './util.js';
import { openExternal, revealPath } from './api.js';
import { renderImage } from './viewers/media.js';
import { renderVideo } from './viewers/media.js';
import { renderAudio } from './viewers/media.js';
import { renderPdf } from './viewers/media.js';
import { renderCode } from './viewers/media.js';
import { renderJson } from './viewers/media.js';
import { renderMarkdown } from './viewers/media.js';
import { renderHtml } from './viewers/media.js';
import { renderSubtitle } from './viewers/media.js';
import { renderDocx, renderSpreadsheet, renderPptx, renderRtf, renderOdt, renderOdp } from './viewers/office.js';
import { renderArchive, renderEpub, renderEmail, renderFont, renderSqlite, renderBinary, renderLegacy } from './viewers/extras.js';
import { renderModel } from './viewers/model.js';

const VIEWERS = {
  image: renderImage,
  svg: renderImage,
  video: renderVideo,
  audio: renderAudio,
  pdf: renderPdf,
  code: renderCode,
  text: renderCode,
  xml: renderCode,
  json: renderJson,
  jsonl: renderJson,
  markdown: renderMarkdown,
  html: renderHtml,
  subtitle: renderSubtitle,
  docx: renderDocx,
  spreadsheet: renderSpreadsheet,
  slides: renderPptx,
  rtf: renderRtf,
  odt: renderOdt,
  odp: renderOdp,
  archive: renderArchive,
  epub: renderEpub,
  email: renderEmail,
  font: renderFont,
  database: renderSqlite,
  sqlite: renderSqlite,
  binary: renderBinary,
  legacy: renderLegacy,
  model: renderModel,
};

const MODE_LABELS = {
  image: '图像',
  svg: '矢量图',
  video: '视频',
  audio: '音频',
  pdf: 'PDF 文档',
  code: '代码',
  text: '文本',
  json: 'JSON 数据',
  jsonl: 'JSON Lines',
  markdown: 'Markdown',
  html: 'HTML 网页',
  subtitle: '字幕',
  docx: 'Word 文档',
  spreadsheet: '电子表格',
  slides: '演示文稿',
  rtf: 'RTF 文档',
  odt: 'OpenDocument 文本',
  odp: 'OpenDocument 演示',
  archive: '压缩包',
  epub: 'EPUB 电子书',
  email: '电子邮件',
  font: '字体',
  database: 'SQLite 数据库',
  sqlite: 'SQLite 数据库',
  binary: '二进制文件',
  legacy: '旧版 Office 文档',
  model: '3D 模型',
  unsupported: '文件',
};

let generation = 0;
let currentCleanup = null;
let currentController = null;
let currentStage = null;

function loadingMarkup(info) {
  const label = MODE_LABELS[info.mode] || info.kind || '文件';
  return `
    <div class="viewer-loading">
      <div class="loading-orb">${icon(info.icon || 'file')}</div>
      <div class="loading-copy">
        <strong>${escapeHtml(info.name || '正在准备预览')}</strong>
        <span>${escapeHtml(label)} · ${formatBytes(info.size)}</span>
        <div class="loading-bar"></div>
      </div>
    </div>`;
}

function errorActionsHTML(info) {
  return `
    <div class="error-actions">
      <button class="btn btn-primary" data-err="retry">${icon('refresh')}重试</button>
      <button class="btn btn-quiet" data-err="external">${icon('external')}用默认应用打开</button>
      <button class="btn btn-quiet" data-err="download">${icon('download')}下载原文件</button>
    </div>`;
}

function bindCommonActions(host, info, ctx) {
  host.querySelectorAll('[data-err]').forEach((button) => {
    button.addEventListener('click', async () => {
      const action = button.dataset.err;
      if (action === 'retry') {
        ctx.retry();
      } else if (action === 'external') {
        try {
          await openExternal(info.path);
          ctx.toast('已交给系统默认应用打开');
        } catch (error) {
          ctx.toast(error.message || '无法打开文件', 'error');
        }
      } else if (action === 'download') {
        window.location.href = ctx.downloadUrl(info.path);
      } else if (action === 'reveal') {
        try {
          await revealPath(info.path);
        } catch (error) {
          ctx.toast(error.message || '无法定位文件', 'error');
        }
      }
    });
  });
}

function renderFailure(stage, info, error, ctx) {
  const message = error?.message || '预览时发生未知错误';
  const detail = error?.detail || '';
  stage.innerHTML = `
    <div class="preview-error">
      <div class="error-card">
        <div class="error-icon">${icon('warning')}</div>
        <span class="eyebrow">PREVIEW INTERRUPTED</span>
        <h3>这段内容没有顺利打开</h3>
        <p>${escapeHtml(message)}</p>
        ${detail ? `<details class="error-detail"><summary>技术细节</summary>${escapeHtml(detail)}</details>` : ''}
        ${errorActionsHTML(info)}
      </div>
    </div>`;
  bindCommonActions(stage, info, ctx);
}

function renderUnsupported(stage, info, ctx) {
  const ext = (info.ext || '').toUpperCase() || 'FILE';
  const isLegacy = ['doc', 'ppt', 'pages', 'numbers', 'key', 'mobi', 'azw', 'azw3', 'msg'].includes(info.ext);
  let message = '这个格式暂时没有内置渲染器。你仍然可以下载原文件，或用系统里安装的默认应用打开它。';
  if (isLegacy) {
    message = '这是较旧的专有格式或电子书封装，完整排版需要对应的原生应用。可以先用默认应用打开，或在原应用中另存为 PDF / DOCX / PPTX 后再预览。';
  }
  if (info.category === 'design') {
    message = '设计稿与 3D 源文件通常依赖专用引擎。FileLens 已识别它的类型，但没有在本机加载完整的编辑器内核。';
  }
  stage.innerHTML = `
    <div class="unsupported-view">
      <div class="unsupported-card">
        <div class="unsupported-icon">${icon(info.icon || 'file')}</div>
        <span class="eyebrow">RECOGNIZED · NOT RENDERED</span>
        <h2>已识别，暂不渲染</h2>
        <p>${escapeHtml(message)}</p>
        <span class="unsupported-ext">${escapeHtml(ext)} · ${escapeHtml(info.kind || '未知文件')}</span>
        <div class="unsupported-actions">
          <button class="btn btn-primary" data-err="external">${icon('external')}用默认应用打开</button>
          <button class="btn btn-quiet" data-err="download">${icon('download')}下载原文件</button>
          <button class="btn btn-quiet" data-err="reveal">${icon('folder')}在资源管理器中显示</button>
        </div>
        <div class="unsupported-tip">提示：PDF、DOCX、XLSX、PPTX、Markdown、代码、压缩包、EPUB、字体与常见媒体格式都可以直接预览。</div>
      </div>
    </div>`;
  bindCommonActions(stage, info, ctx);
}

export const Preview = {
  isActive() {
    return Boolean(currentStage);
  },

  async show(stage, info, options = {}) {
    if (!stage || !info) return;
    if (currentCleanup) {
      try { currentCleanup(); } catch (error) { /* ignore */ }
      currentCleanup = null;
    }
    if (currentController) currentController.abort();
    const controller = new AbortController();
    currentController = controller;
    currentStage = stage;
    const myGeneration = ++generation;
    const retry = () => this.show(stage, info, options);
    stage.dataset.mode = info.mode || 'file';
    stage.innerHTML = loadingMarkup(info);

    const ctx = {
      signal: controller.signal,
      toast: options.toast || (() => {}),
      retry,
      openTransient: options.openTransient,
      openPath: options.openPath,
      downloadUrl: options.downloadUrl,
      openArchiveEntry: options.openArchiveEntry,
      baseDir: options.baseDir || '',
      stage,
    };

    const viewer = VIEWERS[info.mode];
    if (!viewer) {
      if (myGeneration === generation) renderUnsupported(stage, info, ctx);
      return;
    }

    try {
      const cleanup = await viewer(stage, info, ctx);
      if (myGeneration !== generation) {
        if (typeof cleanup === 'function') cleanup();
        return;
      }
      currentCleanup = typeof cleanup === 'function' ? cleanup : null;
      stage.dataset.loaded = '1';
    } catch (error) {
      if (controller.signal.aborted || myGeneration !== generation) return;
      if (error?.name === 'AbortError') return;
      console.error('[FileLens] preview failed', error);
      currentCleanup = null;
      renderFailure(stage, info, error, ctx);
    }
  },

  clear() {
    generation += 1;
    if (currentController) {
      currentController.abort();
      currentController = null;
    }
    if (currentCleanup) {
      try { currentCleanup(); } catch (error) { /* ignore */ }
      currentCleanup = null;
    }
    currentStage = null;
  },
};
