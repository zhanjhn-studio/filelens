import { fetchArrayBuffer, fetchTextFile } from '../api.js';
import {
  basename,
  clamp,
  escapeHtml,
  formatBytes,
  icon,
} from '../util.js';
import { ensureScript } from '../ui.js';

/* ================================================================
   DOCX
   ================================================================ */

function docxFallback(stage, info, ctx, buffer, error) {
  const build = async () => {
    try {
      const zip = await window.JSZip.loadAsync(buffer);
      const file = zip.file('word/document.xml');
      if (!file) throw new Error('文档缺少正文');
      const xml = await file.async('string');
      const doc = new DOMParser().parseFromString(xml, 'application/xml');
      const paragraphs = [...doc.getElementsByTagNameNS('*', 'p')].map((p) => {
        const text = [...p.getElementsByTagNameNS('*', 't')].map((t) => t.textContent).join('');
        return text;
      }).filter((text) => text.trim());
      stage.innerHTML = `
        <div class="legacy-viewer">
          <div class="legacy-toolbar">
            <span class="tb-title">${icon('doc')}${escapeHtml(info.name)}</span>
            <span class="tb-note">文本提取模式</span>
            <span class="tb-spacer"></span>
            <button class="tb-btn" data-docx-ext>${icon('external')}用默认应用打开</button>
          </div>
          <div class="legacy-scroll">
            <div class="legacy-notice">版式渲染失败（${escapeHtml(error?.message || '未知错误')}），下面是文档中的文本内容。</div>
            <div class="legacy-paper">${escapeHtml(paragraphs.join('\n\n') || '没有提取到可读文本。')}</div>
          </div>
        </div>`;
      stage.querySelector('[data-docx-ext]')?.addEventListener('click', () => ctx.toast('请在文件详情中打开系统应用'));
    } catch (fallbackError) {
      throw error;
    }
  };
  return build();
}

export async function renderDocx(stage, info, ctx) {
  if (!window.docx?.renderAsync) throw new Error('Word 预览引擎未加载');
  const buffer = await fetchArrayBuffer(info.path, { signal: ctx.signal });
  if (ctx.signal.aborted) throw new DOMException('Aborted', 'AbortError');
  stage.innerHTML = `
    <div class="office-viewer docx-viewer">
      <div class="office-toolbar">
        <span class="tb-title">${icon('doc')}${escapeHtml(info.name)}</span>
        <span class="docx-page-count" data-docx-count>正在排版</span>
        <span class="tb-spacer"></span>
        <div class="zoom-group">
          <button data-docx-zoom="-1" title="缩小">−</button>
          <span class="zoom-value" data-docx-zoom-value>100%</span>
          <button data-docx-zoom="1" title="放大">+</button>
        </div>
        <button class="tb-btn" data-docx-fit>${icon('fit')}适应宽度</button>
      </div>
      <div class="office-scroll docx-scroll">
        <div class="docx-zoom-wrap" data-docx-zoom-wrap><div data-docx-host></div></div>
      </div>
      <div class="document-loading">
        <div class="loading-orb">${icon('doc')}</div>
        <span>正在还原 Word 版式…</span>
      </div>
    </div>`;
  const host = stage.querySelector('[data-docx-host]');
  const scroll = stage.querySelector('.docx-scroll');
  const zoomWrap = stage.querySelector('[data-docx-zoom-wrap]');
  const zoomValue = stage.querySelector('[data-docx-zoom-value]');
  const countLabel = stage.querySelector('[data-docx-count]');
  let zoom = 1;
  let autoFit = true;

  const applyZoom = () => {
    zoom = clamp(zoom, 0.25, 2.5);
    zoomWrap.style.zoom = String(zoom);
    zoomValue.textContent = `${Math.round(zoom * 100)}%`;
  };

  const fitWidth = ({ allowUpscale = true } = {}) => {
    const width = scroll.clientWidth - 56;
    const page = host.querySelector('section.docx');
    const currentZoom = parseFloat(zoomWrap.style.zoom) || 1;
    const pageWidth = page ? (page.getBoundingClientRect().width / currentZoom || page.offsetWidth || 816) : 816;
    if (pageWidth > 0) {
      let next = width / pageWidth;
      if (!allowUpscale) next = Math.min(1, next);
      zoom = clamp(next, 0.25, 2.2);
      applyZoom();
    }
  };

  try {
    await window.docx.renderAsync(buffer, host, null, {
      className: 'docx',
      inWrapper: true,
      breakPages: true,
      ignoreWidth: false,
      ignoreHeight: false,
      ignoreFonts: false,
      renderHeaders: true,
      renderFooters: true,
      renderFootnotes: true,
      renderEndnotes: true,
      useBase64URL: true,
    });
    if (ctx.signal.aborted) return;
    stage.querySelector('.document-loading')?.remove();
    const pages = host.querySelectorAll('section.docx').length;
    countLabel.textContent = pages > 1 ? `${pages} 个分节` : '连续排版';
    fitWidth({ allowUpscale: false });
    const observer = new ResizeObserver(() => { if (autoFit) fitWidth({ allowUpscale: false }); });
    observer.observe(scroll);
    const cleanupObserver = () => observer.disconnect();
    stage.querySelectorAll('[data-docx-zoom]').forEach((button) => {
      button.addEventListener('click', () => {
        autoFit = false;
        zoom += Number(button.dataset.docxZoom) * 0.1;
        applyZoom();
      });
    });
    stage.querySelector('[data-docx-fit]')?.addEventListener('click', () => {
      autoFit = true;
      fitWidth({ allowUpscale: true });
    });
    // Stash observer cleanup on the returned disposable object.
    return () => {
      cleanupObserver();
      host.innerHTML = '';
    };
  } catch (error) {
    if (error?.name === 'AbortError') throw error;
    stage.querySelector('.document-loading')?.remove();
    await docxFallback(stage, info, ctx, buffer, error);
    return () => {};
  }
}

/* ================================================================
   Spreadsheet
   ================================================================ */

const EXCEL_COLS = (() => {
  const out = [];
  for (let i = 0; i < 702; i += 1) {
    let n = i;
    let label = '';
    do {
      label = String.fromCharCode(65 + (n % 26)) + label;
      n = Math.floor(n / 26) - 1;
    } while (n >= 0);
    out.push(label);
  }
  return out;
})();

function cellDisplay(cell) {
  if (!cell) return '';
  if (cell.w !== undefined) return String(cell.w);
  if (cell.v === undefined || cell.v === null) return '';
  if (cell.t === 'd' && cell.v instanceof Date) {
    try { return cell.v.toLocaleString('zh-CN'); } catch (error) { return String(cell.v); }
  }
  return String(cell.v);
}

function renderSheetTable(sheet, maxRows, maxCols) {
  const range = window.XLSX.utils.decode_range(sheet['!ref']);
  if (!sheet['!ref']) return null;
  const colCount = Math.min(range.e.c - range.s.c + 1, maxCols);
  const rowCount = Math.min(range.e.r - range.s.r + 1, maxRows);
  const colWidths = [];
  for (let c = 0; c < colCount; c += 1) {
    const info = sheet['!cols']?.[range.s.c + c];
    const wch = info?.wch || info?.wpx ? (info.wpx || info.wch * 7.2) : 112;
    colWidths.push(clamp(Math.round(wch), 56, 280));
  }
  const merges = new Map();
  const covered = new Set();
  for (const merge of sheet['!merges'] || []) {
    const sr = merge.s.r - range.s.r;
    const sc = merge.s.c - range.s.c;
    const er = merge.e.r - range.s.r;
    const ec = merge.e.c - range.s.c;
    if (er < 0 || ec < 0 || sr >= rowCount || sc >= colCount) continue;
    merges.set(`${sr}:${sc}`, {
      rowSpan: Math.min(er, rowCount - 1) - sr + 1,
      colSpan: Math.min(ec, colCount - 1) - sc + 1,
    });
    for (let r = sr; r <= Math.min(er, rowCount - 1); r += 1) {
      for (let c = sc; c <= Math.min(ec, colCount - 1); c += 1) {
        if (r !== sr || c !== sc) covered.add(`${r}:${c}`);
      }
    }
  }

  const parts = ['<table class="xlsx-table"><colgroup><col style="width:43px">'];
  for (const width of colWidths) parts.push(`<col style="width:${width}px">`);
  parts.push('</colgroup><thead><tr><th class="corner"></th>');
  for (let c = 0; c < colCount; c += 1) {
    parts.push(`<th>${EXCEL_COLS[range.s.c + c] || '—'}</th>`);
  }
  parts.push('</tr></thead><tbody>');
  for (let r = 0; r < rowCount; r += 1) {
    parts.push(`<tr><th class="rowhead">${range.s.r + r + 1}</th>`);
    for (let c = 0; c < colCount; c += 1) {
      const key = `${r}:${c}`;
      if (covered.has(key)) continue;
      const address = window.XLSX.utils.encode_cell({ r: range.s.r + r, c: range.s.c + c });
      const cell = sheet[address];
      const merge = merges.get(key);
      const spanAttrs = merge ? ` rowspan="${merge.rowSpan}" colspan="${merge.colSpan}"` : '';
      let classes = '';
      if (cell) {
        if (cell.t === 'n') classes += ' is-num';
        if (cell.t === 'b') classes += ' is-bool';
        if (cell.t === 'e') classes += ' is-error';
        if (cell.t === 'd') classes += ' is-date';
        if (cell.f) classes += ' has-formula';
      }
      let text = cellDisplay(cell);
      if (!text && cell?.f) text = `=${cell.f}`;
      const title = cell?.f ? `=${cell.f}` : text;
      if (!cellDisplay(cell) && cell?.f) classes += ' is-formula-raw';
      parts.push(`<td class="${classes.trim()}"${spanAttrs} data-cell="${address}" title="${escapeHtml(title).slice(0, 500)}">${escapeHtml(text)}</td>`);
    }
    parts.push('</tr>');
  }
  parts.push('</tbody></table>');
  return {
    html: parts.join(''),
    colCount,
    rowCount,
    totalRows: range.e.r - range.s.r + 1,
    totalCols: range.e.c - range.s.c + 1,
  };
}

export async function renderSpreadsheet(stage, info, ctx) {
  if (!window.XLSX) throw new Error('表格引擎未加载');
  let workbook;
  if (['csv', 'tsv'].includes(info.ext)) {
    const text = await fetchTextFile(info.path, { signal: ctx.signal });
    if (text.binary) throw new Error('CSV 文件不是文本编码');
    workbook = window.XLSX.read(text.content, {
      type: 'string',
      cellDates: true,
      sheetRows: 5000,
      raw: false,
    });
  } else {
    const buffer = await fetchArrayBuffer(info.path, { signal: ctx.signal });
    workbook = window.XLSX.read(buffer, {
      type: 'array',
      cellDates: true,
      cellStyles: false,
      sheetRows: 5000,
      cellText: true,
    });
  }
  if (ctx.signal.aborted) throw new DOMException('Aborted', 'AbortError');
  const sheetNames = workbook.SheetNames || [];
  if (!sheetNames.length) throw new Error('工作簿中没有工作表');
  let active = sheetNames[0];
  let visibleRows = 300;
  const maxCols = 90;
  const fileLabel = basename(info.path);

  stage.innerHTML = `
    <div class="sheet-viewer">
      <div class="sheet-topbar">
        <span class="tb-title">${icon('sheet')}<span>${escapeHtml(fileLabel)}</span></span>
        <span class="sheet-badge">${sheetNames.length} 个工作表</span>
        <span class="tb-spacer"></span>
        <span class="sheet-badge">${formatBytes(info.size)}</span>
      </div>
      <div class="sheet-tabs" data-sheet-tabs></div>
      <div class="sheet-formula">
        <div class="sheet-cell-ref" data-cell-ref>A1</div>
        <div class="formula-icon">fx</div>
        <input data-formula-input value="" readonly aria-label="单元格内容">
      </div>
      <div class="sheet-scroll" data-sheet-scroll></div>
      <div class="sheet-footer">
        <span data-sheet-status>—</span>
        <span class="tb-spacer"></span>
        <button class="load-more" data-sheet-more hidden>再显示 400 行</button>
        <span>只读预览 · 公式优先显示缓存值</span>
      </div>
    </div>`;

  const tabs = stage.querySelector('[data-sheet-tabs]');
  const scroll = stage.querySelector('[data-sheet-scroll]');
  const ref = stage.querySelector('[data-cell-ref]');
  const formula = stage.querySelector('[data-formula-input]');
  const status = stage.querySelector('[data-sheet-status]');
  const more = stage.querySelector('[data-sheet-more]');

  const drawTabs = () => {
    tabs.innerHTML = sheetNames.map((name) => `
      <button class="sheet-tab ${name === active ? 'is-active' : ''}" data-sheet="${escapeHtml(name)}">
        <span class="sheet-dot"></span>${escapeHtml(name)}
      </button>`).join('');
    tabs.querySelectorAll('[data-sheet]').forEach((tab) => {
      tab.addEventListener('click', () => {
        if (active === tab.dataset.sheet) return;
        active = tab.dataset.sheet;
        visibleRows = 300;
        drawTabs();
        drawSheet();
      });
    });
  };

  const drawSheet = () => {
    const sheet = workbook.Sheets[active];
    if (!sheet || !sheet['!ref']) {
      scroll.innerHTML = '<div class="sheet-empty">这个工作表是空的。</div>';
      status.textContent = '空工作表';
      more.hidden = true;
      return;
    }
    const table = renderSheetTable(sheet, visibleRows, maxCols);
    scroll.innerHTML = table.html;
    scroll.scrollTop = 0;
    scroll.scrollLeft = 0;
    status.textContent = `${table.totalRows.toLocaleString('zh-CN')} 行 × ${table.totalCols.toLocaleString('zh-CN')} 列${table.totalCols > maxCols ? ' · 仅显示前 ' + maxCols + ' 列' : ''}`;
    more.hidden = table.totalRows <= visibleRows;
    more.textContent = `再显示 400 行（已显示 ${table.rowCount} / ${table.totalRows}）`;
    more.onclick = () => {
      visibleRows += 400;
      const oldScroll = scroll.scrollTop;
      drawSheet();
      scroll.scrollTop = oldScroll;
    };
    scroll.querySelectorAll('td[data-cell]').forEach((td) => {
      td.addEventListener('click', () => {
        scroll.querySelectorAll('td.is-selected').forEach((el) => el.classList.remove('is-selected'));
        td.classList.add('is-selected');
        const address = td.dataset.cell;
        const cell = sheet[address];
        ref.textContent = address;
        formula.value = cell?.f ? `=${cell.f}` : (cell?.w ?? cell?.v ?? '');
      });
    });
    ref.textContent = 'A1';
    formula.value = sheet.A1?.f ? `=${sheet.A1.f}` : (sheet.A1?.w ?? sheet.A1?.v ?? '');
  };

  drawTabs();
  drawSheet();
  return () => {};
}

/* ================================================================
   PPTX
   ================================================================ */

async function pptxTextFallback(stage, info, ctx, buffer, error) {
  const zip = await window.JSZip.loadAsync(buffer);
  const slideFiles = Object.keys(zip.files)
    .filter((name) => /^ppt\/slides\/slide\d+\.xml$/.test(name))
    .sort((a, b) => Number(a.match(/slide(\d+)/)?.[1]) - Number(b.match(/slide(\d+)/)?.[1]));
  const slides = [];
  for (const name of slideFiles) {
    const xml = await zip.file(name).async('string');
    const doc = new DOMParser().parseFromString(xml, 'application/xml');
    const texts = [...doc.getElementsByTagNameNS('*', 't')].map((node) => node.textContent.trim()).filter(Boolean);
    slides.push(texts);
  }
  stage.innerHTML = `
    <div class="pptx-viewer">
      <div class="pptx-topbar">
        <span class="tb-title">${icon('slides')}${escapeHtml(info.name)}</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-pptx-ext>${icon('external')}用默认应用打开</button>
      </div>
      <div class="pptx-scroll">
        <div class="pptx-fallback">
          <div class="warn-strip">${icon('warning')}<span>版式渲染失败（${escapeHtml(error?.message || '未知错误')}），已提取每页文字内容。</span></div>
          ${slides.map((texts, index) => `<div class="slide-fallback"><h4>SLIDE ${index + 1}</h4>${texts.map((text) => `<p>${escapeHtml(text)}</p>`).join('') || '<p style="color:#a3a99b">（无文字）</p>'}</div>`).join('')}
        </div>
      </div>
    </div>`;
  stage.querySelector('[data-pptx-ext]')?.addEventListener('click', () => ctx.toast('可从预览栏的更多操作中打开系统应用'));
}

export async function renderPptx(stage, info, ctx) {
  await ensureScript('/vendor/pptx-preview.umd.js', () => Boolean(window.pptxPreview));
  const buffer = await fetchArrayBuffer(info.path, { signal: ctx.signal });
  if (ctx.signal.aborted) throw new DOMException('Aborted', 'AbortError');
  const sizeText = info.details?.office?.slideSize || '';
  let ratio = 9 / 16;
  const match = sizeText.match(/([\d.]+)\s*×\s*([\d.]+)/);
  if (match) ratio = Number(match[1]) / Number(match[2]);

  stage.innerHTML = `
    <div class="pptx-viewer">
      <div class="pptx-topbar">
        <span class="tb-title">${icon('slides')}${escapeHtml(info.name)}</span>
        <span class="sheet-badge" data-pptx-count>正在解析幻灯片</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-pptx-first>${icon('arrow-left')}第一页</button>
      </div>
      <div class="pptx-scroll">
        <div class="pptx-host" data-pptx-host></div>
      </div>
      <div class="pptx-nav">
        <button data-pptx-prev title="上一页">${icon('chevron-left')}</button>
        <span class="pptx-page" data-pptx-page>1 / —</span>
        <button data-pptx-next title="下一页">${icon('chevron-right')}</button>
      </div>
      <div class="document-loading pptx-loading">
        <div class="loading-orb">${icon('slides')}</div>
        <span>正在还原演示文稿…</span>
        <div class="loading-bar"></div>
      </div>
    </div>`;

  const host = stage.querySelector('[data-pptx-host]');
  const countBadge = stage.querySelector('[data-pptx-count]');
  const pageLabel = stage.querySelector('[data-pptx-page]');
  const scroll = stage.querySelector('.pptx-scroll');
  let slideEls = [];
  let current = 0;
  let observer = null;
  let programmaticScrollUntil = 0;

  try {
    const available = Math.max(320, stage.clientWidth - 56);
    const width = Math.min(available, 1180);
    const height = Math.round(width * ratio);
    const previewer = window.pptxPreview.init(host, { width, height });
    await previewer.preview(buffer);
    if (ctx.signal.aborted) return;
    stage.querySelector('.document-loading')?.remove();
    slideEls = [...host.querySelectorAll('.pptx-preview-slide-wrapper')];
    slideEls.forEach((slide, index) => {
      const badge = document.createElement('span');
      badge.className = 'pptx-slide-number';
      badge.textContent = `${index + 1}`;
      slide.appendChild(badge);
    });
    countBadge.textContent = `${slideEls.length} 页`;
    pageLabel.textContent = `1 / ${slideEls.length || '—'}`;
    const goTo = (index) => {
      if (!slideEls.length) return;
      current = clamp(index, 0, slideEls.length - 1);
      programmaticScrollUntil = Date.now() + 800;
      slideEls[current].scrollIntoView({ behavior: 'smooth', block: 'start' });
      pageLabel.textContent = `${current + 1} / ${slideEls.length}`;
    };
    stage.querySelector('[data-pptx-prev]')?.addEventListener('click', () => goTo(current - 1));
    stage.querySelector('[data-pptx-next]')?.addEventListener('click', () => goTo(current + 1));
    stage.querySelector('[data-pptx-first]')?.addEventListener('click', () => goTo(0));
    observer = new IntersectionObserver((entries) => {
      if (Date.now() < programmaticScrollUntil) return;
      const visible = entries.filter((entry) => entry.isIntersecting).sort((a, b) => b.intersectionRatio - a.intersectionRatio)[0];
      if (visible) {
        const index = slideEls.indexOf(visible.target);
        if (index >= 0) {
          current = index;
          pageLabel.textContent = `${index + 1} / ${slideEls.length}`;
        }
      }
    }, { root: scroll, threshold: [0.3, 0.6] });
    slideEls.forEach((slide) => observer.observe(slide));
  } catch (error) {
    if (error?.name === 'AbortError') throw error;
    stage.querySelector('.document-loading')?.remove();
    await pptxTextFallback(stage, info, ctx, buffer, error);
    return () => {};
  }

  return () => {
    if (observer) observer.disconnect();
    host.innerHTML = '';
  };
}

/* ================================================================
   RTF
   ================================================================ */

export async function renderRtf(stage, info, ctx) {
  await ensureScript('/vendor/WMFJS.bundle.min.js', () => Boolean(window.WMFJS));
  await ensureScript('/vendor/EMFJS.bundle.min.js', () => Boolean(window.EMFJS));
  await ensureScript('/vendor/RTFJS.bundle.min.js', () => Boolean(window.RTFJS));
  const buffer = await fetchArrayBuffer(info.path, { signal: ctx.signal });
  if (ctx.signal.aborted) throw new DOMException('Aborted', 'AbortError');
  stage.innerHTML = `
    <div class="rtf-viewer">
      <div class="rtf-toolbar">
        <span class="tb-title">${icon('doc')}${escapeHtml(info.name)}</span>
        <span class="tb-note">RTF 版式预览</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-rtf-raw>${icon('code')}查看源码</button>
      </div>
      <div class="rtf-scroll">
        <div class="rtf-paper" data-rtf-paper>正在排版…</div>
      </div>
    </div>`;
  const paper = stage.querySelector('[data-rtf-paper]');
  try {
    window.RTFJS.loggingEnabled?.(false);
    window.WMFJS.loggingEnabled?.(false);
    window.EMFJS.loggingEnabled?.(false);
    const doc = new window.RTFJS.Document(buffer);
    const elements = await doc.render();
    if (ctx.signal.aborted) return;
    paper.innerHTML = '';
    if (Array.isArray(elements)) elements.forEach((element) => paper.appendChild(element));
    else if (elements) paper.appendChild(elements);
    if (!paper.childNodes.length) paper.innerHTML = '<div class="rtf-fallback">没有从 RTF 中提取到内容。</div>';
  } catch (error) {
    if (error?.name === 'AbortError') throw error;
    paper.innerHTML = `<div class="rtf-fallback">RTF 排版失败：${escapeHtml(error.message || error)}</div>`;
  }
  stage.querySelector('[data-rtf-raw]')?.addEventListener('click', async () => {
    try {
      const data = await fetchTextFile(info.path, { signal: ctx.signal });
      const { buildCodeViewer } = await import('./media.js');
      buildCodeViewer(stage, info, data, ctx, {
        language: 'plaintext',
        title: `${info.name} · 源码`,
        topActions: `<button class="tb-btn" data-rtf-back>${icon('eye')}返回</button>`,
        onMount: (host) => host.querySelector('[data-rtf-back]')?.addEventListener('click', () => renderRtf(stage, info, ctx)),
      });
    } catch (error) {
      ctx.toast(error.message || '无法读取源码', 'error');
    }
  });
  return () => { paper.innerHTML = ''; };
}

/* ================================================================
   ODF parsing helpers
   ================================================================ */

const ODF_NS = {
  office: 'urn:oasis:names:tc:opendocument:xmlns:office:1.0',
  text: 'urn:oasis:names:tc:opendocument:xmlns:text:1.0',
  style: 'urn:oasis:names:tc:opendocument:xmlns:style:1.0',
  fo: 'urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0',
  table: 'urn:oasis:names:tc:opendocument:xmlns:table:1.0',
  draw: 'urn:oasis:names:tc:opendocument:xmlns:drawing:1.0',
  xlink: 'http://www.w3.org/1999/xlink',
  svg: 'urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0',
  presentation: 'urn:oasis:names:tc:opendocument:xmlns:presentation:1.0',
};

function odfAttr(node, ns, name) {
  return node.getAttributeNS(ODF_NS[ns], name) || node.getAttribute(`${ns}:${name}`) || '';
}

function localName(node) {
  return node.localName || node.nodeName.split(':').pop();
}

function styleMapFrom(doc) {
  const map = new Map();
  const styles = doc.getElementsByTagNameNS(ODF_NS.style, 'style');
  for (const style of styles) {
    const name = odfAttr(style, 'style', 'name');
    if (!name) continue;
    const textProps = style.getElementsByTagNameNS(ODF_NS.style, 'text-properties')[0];
    const paraProps = style.getElementsByTagNameNS(ODF_NS.style, 'paragraph-properties')[0];
    const data = {};
    if (textProps) {
      data.bold = odfAttr(textProps, 'fo', 'font-weight') === 'bold' || odfAttr(textProps, 'fo', 'font-weight') === '600';
      data.italic = odfAttr(textProps, 'fo', 'font-style') === 'italic';
      data.underline = Boolean(odfAttr(textProps, 'style', 'text-underline-style') || odfAttr(textProps, 'style', 'text-underline'));
      data.size = odfAttr(textProps, 'fo', 'font-size');
      data.color = odfAttr(textProps, 'fo', 'color');
      data.font = odfAttr(textProps, 'style', 'font-name');
      data.background = odfAttr(textProps, 'fo', 'background-color');
    }
    if (paraProps) {
      data.align = odfAttr(paraProps, 'fo', 'text-align');
      data.marginTop = odfAttr(paraProps, 'fo', 'margin-top');
      data.marginBottom = odfAttr(paraProps, 'fo', 'margin-bottom');
      data.pageBreak = odfAttr(paraProps, 'fo', 'break-before') === 'page';
    }
    map.set(name, data);
  }
  return map;
}

function applyTextStyle(el, style) {
  if (!style) return;
  if (style.bold) el.style.fontWeight = '700';
  if (style.italic) el.style.fontStyle = 'italic';
  if (style.underline) el.style.textDecoration = 'underline';
  if (style.color) el.style.color = style.color;
  if (style.size) el.style.fontSize = style.size;
  if (style.background && style.background !== 'transparent') el.style.background = style.background;
}

function applyParaStyle(el, style) {
  if (!style) return;
  if (style.align) el.style.textAlign = style.align === 'start' ? 'left' : style.align === 'end' ? 'right' : style.align;
  if (style.marginTop) el.style.marginTop = style.marginTop;
  if (style.marginBottom) el.style.marginBottom = style.marginBottom;
  if (style.pageBreak) el.classList.add('page-break');
  applyTextStyle(el, style);
}

export async function renderOdt(stage, info, ctx) {
  const buffer = await fetchArrayBuffer(info.path, { signal: ctx.signal });
  const zip = await window.JSZip.loadAsync(buffer);
  const contentFile = zip.file('content.xml');
  if (!contentFile) throw new Error('ODT 缺少 content.xml');
  const xml = await contentFile.async('string');
  const stylesXmlFile = zip.file('styles.xml');
  const stylesXml = stylesXmlFile ? await stylesXmlFile.async('string') : '';
  const doc = new DOMParser().parseFromString(xml, 'application/xml');
  const styleMap = styleMapFrom(doc);
  if (stylesXml) {
    const sd = new DOMParser().parseFromString(stylesXml, 'application/xml');
    for (const [key, value] of styleMapFrom(sd)) if (!styleMap.has(key)) styleMap.set(key, value);
  }
  const objectUrls = [];
  const imageFor = async (href) => {
    let file = zip.file(href);
    if (!file) {
      try { file = zip.file(decodeURIComponent(href)); } catch (error) { /* ignore */ }
    }
    if (!file) return null;
    const blob = await file.async('blob');
    const url = URL.createObjectURL(blob);
    objectUrls.push(url);
    return url;
  };

  const body = doc.getElementsByTagNameNS(ODF_NS.office, 'text')[0];
  if (!body) throw new Error('ODT 没有正文');

  const root = document.createElement('div');
  root.className = 'odf-prose';

  const renderInline = async (node) => {
    const fragment = document.createDocumentFragment();
    for (const child of node.childNodes) {
      if (child.nodeType === Node.TEXT_NODE) {
        fragment.appendChild(document.createTextNode(child.nodeValue.replace(/\s+/g, ' ')));
        continue;
      }
      if (child.nodeType !== Node.ELEMENT_NODE) continue;
      const name = localName(child);
      if (name === 's') {
        const count = Number(odfAttr(child, 'text', 'c') || 1);
        fragment.appendChild(document.createTextNode(' '.repeat(count)));
      } else if (name === 'tab') {
        fragment.appendChild(document.createTextNode('\t'));
      } else if (name === 'line-break') {
        fragment.appendChild(document.createElement('br'));
      } else if (name === 'span') {
        const span = document.createElement('span');
        applyTextStyle(span, styleMap.get(odfAttr(child, 'text', 'style-name')));
        span.appendChild(await renderInline(child));
        fragment.appendChild(span);
      } else if (name === 'a') {
        const anchor = document.createElement('a');
        anchor.href = odfAttr(child, 'xlink', 'href') || '#';
        anchor.target = '_blank';
        anchor.rel = 'noopener noreferrer';
        anchor.appendChild(await renderInline(child));
        fragment.appendChild(anchor);
      } else if (name === 'bookmark' || name === 'bookmark-start' || name === 'bookmark-end') {
        continue;
      } else {
        fragment.appendChild(await renderInline(child));
      }
    }
    return fragment;
  };

  const renderTable = async (tableNode) => {
    const table = document.createElement('table');
    const rows = [...tableNode.children].filter((node) => localName(node) === 'table-row');
    for (const rowNode of rows) {
      const tr = document.createElement('tr');
      for (const cellNode of rowNode.children) {
        const cn = localName(cellNode);
        if (cn === 'covered-table-cell') continue;
        if (cn !== 'table-cell' && cn !== 'table-header-cell') continue;
        const td = document.createElement(cn === 'table-header-cell' ? 'th' : 'td');
        const colSpan = Number(odfAttr(cellNode, 'table', 'number-columns-spanned') || 1);
        const rowSpan = Number(odfAttr(cellNode, 'table', 'number-rows-spanned') || 1);
        if (colSpan > 1) td.colSpan = colSpan;
        if (rowSpan > 1) td.rowSpan = rowSpan;
        for (const child of cellNode.children) {
          const n = localName(child);
          if (n === 'p' || n === 'h') {
            const p = document.createElement(n === 'h' ? 'p' : 'p');
            p.appendChild(await renderInline(child));
            td.appendChild(p);
          } else if (n === 'list') {
            td.appendChild(await renderList(child));
          }
        }
        tr.appendChild(td);
      }
      table.appendChild(tr);
    }
    return table;
  };

  const renderList = async (listNode) => {
    const isNumbered = odfAttr(listNode, 'text', 'style-name')?.toLowerCase().includes('number');
    const list = document.createElement(isNumbered ? 'ol' : 'ul');
    for (const item of listNode.children) {
      if (localName(item) !== 'list-item') continue;
      const li = document.createElement('li');
      for (const child of item.children) {
        const n = localName(child);
        if (n === 'p' || n === 'h') {
          const p = document.createElement('p');
          p.style.margin = '0.15em 0';
          p.appendChild(await renderInline(child));
          li.appendChild(p);
        } else if (n === 'list') {
          li.appendChild(await renderList(child));
        }
      }
      list.appendChild(li);
    }
    return list;
  };

  const renderBlock = async (node) => {
    const name = localName(node);
    if (name === 'p' || name === 'h') {
      const tag = name === 'h' ? `h${clamp(Number(odfAttr(node, 'text', 'outline-level') || 1), 1, 6)}` : 'p';
      const block = document.createElement(tag);
      applyParaStyle(block, styleMap.get(odfAttr(node, 'text', 'style-name')));
      block.appendChild(await renderInline(node));
      if (!block.textContent.trim() && !block.querySelector('img,br')) return null;
      return block;
    }
    if (name === 'list') return renderList(node);
    if (name === 'table') return renderTable(node);
    if (name === 'section') {
      const frag = document.createDocumentFragment();
      for (const child of node.children) {
        const block = await renderBlock(child);
        if (block) frag.appendChild(block);
      }
      return frag;
    }
    if (name === 'frame') {
      const image = node.getElementsByTagNameNS(ODF_NS.draw, 'image')[0];
      if (image) {
        const href = odfAttr(image, 'xlink', 'href');
        if (href) {
          const url = await imageFor(href);
          if (url) {
            const img = document.createElement('img');
            img.src = url;
            img.loading = 'lazy';
            const width = odfAttr(node, 'svg', 'width');
            const height = odfAttr(node, 'svg', 'height');
            if (width && !width.includes('%')) img.style.width = width;
            if (height && !height.includes('%')) img.style.height = 'auto';
            return img;
          }
        }
      }
      return null;
    }
    if (name === 'soft-page-break') {
      const hr = document.createElement('hr');
      hr.className = 'page-break';
      return hr;
    }
    return null;
  };

  for (const child of body.children) {
    const block = await renderBlock(child);
    if (block) root.appendChild(block);
  }

  stage.innerHTML = `
    <div class="odf-viewer">
      <div class="odf-toolbar">
        <span class="tb-title">${icon('doc')}${escapeHtml(info.name)}</span>
        <span class="tb-note">OpenDocument 文本 · 简化排版</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-odf-ext>${icon('external')}用默认应用打开</button>
      </div>
      <div class="odf-scroll">
        <article class="odf-paper"><div class="odf-prose" data-odf-body></div></article>
      </div>
    </div>`;
  stage.querySelector('[data-odf-body]').appendChild(root);
  stage.querySelector('[data-odf-ext]')?.addEventListener('click', () => ctx.toast('可从预览栏的更多操作中打开系统应用'));
  return () => {
    objectUrls.forEach((url) => URL.revokeObjectURL(url));
  };
}

export async function renderOdp(stage, info, ctx) {
  const buffer = await fetchArrayBuffer(info.path, { signal: ctx.signal });
  const zip = await window.JSZip.loadAsync(buffer);
  const contentFile = zip.file('content.xml');
  if (!contentFile) throw new Error('ODP 缺少 content.xml');
  const xml = await contentFile.async('string');
  const stylesFile = zip.file('styles.xml');
  const stylesXml = stylesFile ? await stylesFile.async('string') : '';
  const doc = new DOMParser().parseFromString(xml, 'application/xml');
  const styleMap = styleMapFrom(doc);
  if (stylesXml) {
    for (const [key, value] of styleMapFrom(new DOMParser().parseFromString(stylesXml, 'application/xml'))) {
      if (!styleMap.has(key)) styleMap.set(key, value);
    }
  }
  const objectUrls = [];
  const imageFor = async (href) => {
    let file = zip.file(href);
    if (!file) {
      try { file = zip.file(decodeURIComponent(href)); } catch (error) { /* ignore */ }
    }
    if (!file) return null;
    const blob = await file.async('blob');
    const url = URL.createObjectURL(blob);
    objectUrls.push(url);
    return url;
  };

  const lengthPx = (val, fallback = 0) => {
    if (!val) return fallback;
    const n = parseFloat(val);
    if (!Number.isFinite(n)) return fallback;
    if (val.endsWith('cm')) return n * 37.795;
    if (val.endsWith('mm')) return n * 3.7795;
    if (val.endsWith('in')) return n * 96;
    if (val.endsWith('pt')) return n * 1.3333;
    if (val.endsWith('pc')) return n * 16;
    return n;
  };
  let slideW = 0;
  let slideH = 0;
  const layouts = doc.getElementsByTagNameNS(ODF_NS.style, 'page-layout-properties');
  if (layouts.length) {
    slideW = lengthPx(odfAttr(layouts[0], 'svg', 'width'));
    slideH = lengthPx(odfAttr(layouts[0], 'svg', 'height'));
  }
  if (!slideW || !slideH) { slideW = 960; slideH = 540; }

  const pages = doc.getElementsByTagNameNS(ODF_NS.draw, 'page');
  const slides = [];
  for (const page of pages) {
    const slide = document.createElement('div');
    slide.className = 'odp-slide';
    const frames = [...page.getElementsByTagNameNS(ODF_NS.draw, 'frame')];
    let used = 0;
    for (const frame of frames) {
      const x = lengthPx(odfAttr(frame, 'svg', 'x')) || 0;
      const y = lengthPx(odfAttr(frame, 'svg', 'y')) || 0;
      const w = lengthPx(odfAttr(frame, 'svg', 'width')) || slideW;
      const h = lengthPx(odfAttr(frame, 'svg', 'height')) || slideH;
      const box = document.createElement('div');
      box.className = 'odp-box';
      box.style.left = `${(x / slideW) * 100}%`;
      box.style.top = `${(y / slideH) * 100}%`;
      box.style.width = `${(w / slideW) * 100}%`;
      box.style.height = `${(h / slideH) * 100}%`;
      const image = frame.getElementsByTagNameNS(ODF_NS.draw, 'image')[0];
      if (image) {
        const url = await imageFor(odfAttr(image, 'xlink', 'href'));
        if (url) {
          const img = document.createElement('img');
          img.src = url;
          img.style.width = '100%';
          img.style.height = '100%';
          box.appendChild(img);
        }
      }
      const textBox = frame.getElementsByTagNameNS(ODF_NS.draw, 'text-box')[0];
      if (textBox) {
        for (const child of textBox.children) {
          const name = localName(child);
          if (name !== 'p' && name !== 'h') continue;
          const p = document.createElement(name === 'h' ? 'h2' : 'p');
          applyParaStyle(p, styleMap.get(odfAttr(child, 'text', 'style-name')));
          const text = [...child.getElementsByTagNameNS(ODF_NS.text, 'span')].length
            ? child.textContent
            : child.textContent;
          p.textContent = text.replace(/\s+/g, ' ').trim();
          if (!p.textContent) continue;
          p.style.fontSize = name === 'h' ? 'clamp(15px, 2.4vw, 30px)' : 'clamp(9px, 1.25vw, 16px)';
          box.appendChild(p);
        }
      }
      if (box.childNodes.length) {
        slide.appendChild(box);
        used += 1;
      }
    }
    if (!used) {
      const empty = document.createElement('div');
      empty.className = 'odp-empty';
      empty.textContent = '（这一页没有可读取的文字或图像）';
      slide.appendChild(empty);
    }
    const number = document.createElement('span');
    number.className = 'odp-slide-no';
    number.textContent = String(slides.length + 1);
    slide.appendChild(number);
    slides.push(slide);
  }

  stage.innerHTML = `
    <div class="odf-viewer">
      <div class="odf-toolbar">
        <span class="tb-title">${icon('slides')}${escapeHtml(info.name)}</span>
        <span class="tb-note">${slides.length} 页 · 简化版式预览</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-odp-ext>${icon('external')}用默认应用打开</button>
      </div>
      <div class="odp-scroll">
        <div class="odp-slides" data-odp-slides></div>
      </div>
    </div>`;
  const host = stage.querySelector('[data-odp-slides]');
  host.style.setProperty('--odp-ratio', String(slideW / slideH));
  slides.forEach((slide) => host.appendChild(slide));
  if (!slides.length) host.innerHTML = '<div class="odp-empty">这个演示文稿没有页面。</div>';
  stage.querySelector('[data-odp-ext]')?.addEventListener('click', () => ctx.toast('可从预览栏的更多操作中打开系统应用'));
  return () => { objectUrls.forEach((url) => URL.revokeObjectURL(url)); };
}
