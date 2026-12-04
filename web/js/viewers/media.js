import {
  coverUrl,
  fetchArrayBuffer,
  fetchTextFile,
  imageUrl,
  openExternal,
  rawUrl,
} from '../api.js';
import {
  basename,
  clamp,
  copyText,
  dirname,
  escapeHtml,
  formatBytes,
  formatDate,
  formatDuration,
  icon,
  isAnimatedGif,
  resolveLocalHref,
} from '../util.js';
import { mountShadow, tbButton } from '../ui.js';

const $ = (selector, root = document) => root.querySelector(selector);

function bindFailureActions(host, info, ctx, { title = '无法预览这个文件', message = '' } = {}) {
  host.innerHTML = `
    <div class="preview-error">
      <div class="error-card">
        <div class="error-icon">${icon('warning')}</div>
        <span class="eyebrow">PREVIEW INTERRUPTED</span>
        <h3>${escapeHtml(title)}</h3>
        <p>${escapeHtml(message || '浏览器无法解码此文件，或文件已经损坏。')}</p>
        <div class="error-actions">
          <button class="btn btn-primary" data-local-action="retry">${icon('refresh')}重试</button>
          <button class="btn btn-quiet" data-local-action="external">${icon('external')}用默认应用打开</button>
          <button class="btn btn-quiet" data-local-action="download">${icon('download')}下载</button>
        </div>
      </div>
    </div>`;
  host.querySelectorAll('[data-local-action]').forEach((button) => {
    button.addEventListener('click', async () => {
      const action = button.dataset.localAction;
      if (action === 'retry') ctx.retry();
      if (action === 'external') {
        try {
          await openExternal(info.path);
        } catch (error) {
          ctx.toast(error.message || '无法打开', 'error');
        }
      }
      if (action === 'download') window.location.href = ctx.downloadUrl(info.path);
    });
  });
}

/* ================================================================
   Image
   ================================================================ */

export async function renderImage(stage, info, ctx) {
  const imageInfo = info.image || info.details?.image || {};
  const isSvg = info.ext === 'svg';
  const source = isSvg || imageInfo.native ? rawUrl(info.path) : imageUrl(info.path, { max: 7000, cacheKey: info.mtime });
  const background = ['png', 'gif', 'webp', 'svg', 'ico'].includes(info.ext) ? 'checker' : 'dark';

  stage.innerHTML = `
    <div class="image-viewer">
      <div class="image-viewport" data-bg="${background}">
        <div class="image-pan"><img alt="${escapeHtml(info.name || '')}" draggable="false" decoding="async" src="${source}"></div>
        <div class="image-hint">滚轮缩放 · 拖动平移 · 双击适应</div>
        <div class="image-badge">${escapeHtml((imageInfo.format || info.ext || '').toUpperCase())} · ${imageInfo.width || '—'} × ${imageInfo.height || '—'}</div>
        <div class="image-floatbar">
          <button class="image-tool" data-img="zoom-out" title="缩小 (-)">${icon('zoom-out')}</button>
          <span class="image-zoom" data-img="zoom-label">100%</span>
          <button class="image-tool" data-img="zoom-in" title="放大 (+)">${icon('zoom-in')}</button>
          <span class="tb-sep"></span>
          <button class="image-tool" data-img="fit" title="适应窗口 (F)">${icon('fit')}</button>
          <button class="image-zoom" data-img="actual" title="原始尺寸 (1)">1:1</button>
          <button class="image-tool" data-img="rotate" title="旋转 (R)">${icon('rotate')}</button>
          <span class="tb-sep"></span>
          <button class="image-tool" data-img="bg" title="切换背景">${icon('image')}</button>
        </div>
        <div class="viewer-loading" data-img-loading>
          <div class="loading-orb">${icon('image')}</div>
          <div class="loading-copy"><strong>正在解码图像</strong><span>${escapeHtml(info.name || '')}</span></div>
        </div>
      </div>
    </div>`;

  const viewport = $('.image-viewport', stage);
  const pan = $('.image-pan', stage);
  const img = $('.image-pan img', stage);
  const zoomLabel = $('[data-img="zoom-label"]', stage);
  const loading = $('[data-img-loading]', stage);
  if (isSvg && imageInfo.width && imageInfo.height) {
    img.style.width = `${imageInfo.width}px`;
    img.style.height = `${imageInfo.height}px`;
  }
  let scale = 1;
  let tx = 0;
  let ty = 0;
  let rotation = 0;
  let fitScale = 1;
  let dragging = false;
  let startX = 0;
  let startY = 0;
  let startTx = 0;
  let startTy = 0;
  let fitted = true;
  let naturalW = imageInfo.width || 0;
  let naturalH = imageInfo.height || 0;
  let disposed = false;

  function apply() {
    pan.style.transform = `translate(-50%, -50%) translate(${tx}px, ${ty}px) rotate(${rotation}deg) scale(${scale})`;
    if (zoomLabel) zoomLabel.textContent = `${Math.round(scale * 100)}%`;
  }

  function dimsForRotation() {
    const rotated = Math.abs(rotation % 180) === 90;
    return rotated ? [naturalH, naturalW] : [naturalW, naturalH];
  }

  function fit() {
    if (!naturalW || !naturalH) return;
    const rect = viewport.getBoundingClientRect();
    const [w, h] = dimsForRotation();
    fitScale = Math.min((rect.width - 62) / w, (rect.height - 72) / h, 1);
    scale = clamp(fitScale, 0.03, 12);
    tx = 0;
    ty = 0;
    fitted = true;
    apply();
  }

  function actualSize() {
    scale = 1;
    tx = 0;
    ty = 0;
    fitted = false;
    apply();
  }

  function zoomBy(factor) {
    const next = clamp(scale * factor, 0.03, 12);
    if (Math.abs(next - scale) < 0.0001) return;
    scale = next;
    fitted = Math.abs(scale - fitScale) < 0.002;
    apply();
  }

  const finishImageLoad = () => {
    if (!(isSvg && imageInfo.width && imageInfo.height)) {
      naturalW = img.naturalWidth || naturalW;
      naturalH = img.naturalHeight || naturalH;
    }
    if (loading && loading.isConnected) loading.remove();
    fit();
    const badge = $('.image-badge', stage);
    if (badge) {
      const animated = isAnimatedGif(info.name, { image: imageInfo });
      badge.textContent = `${(imageInfo.format || info.ext || '').toUpperCase()} · ${naturalW} × ${naturalH}${animated ? ' · 动图' : ''}`;
    }
  };
  img.addEventListener('load', finishImageLoad);
  if (img.complete && img.naturalWidth) {
    // Cached image: the load event may have fired before the listener attached.
    window.setTimeout(finishImageLoad, 0);
  }

  img.addEventListener('error', () => {
    if (loading) loading.remove();
    bindFailureActions(stage, info, ctx, {
      title: '图像解码失败',
      message: '浏览器或本地转换引擎无法读取这张图片。它可能是损坏的文件，或使用了尚未支持的编码。',
    });
  });

  viewport.addEventListener('wheel', (event) => {
    event.preventDefault();
    const factor = event.deltaY < 0 ? 1.11 : 0.9;
    zoomBy(factor);
  }, { passive: false });

  viewport.addEventListener('pointerdown', (event) => {
    if (event.button !== 0) return;
    dragging = true;
    startX = event.clientX;
    startY = event.clientY;
    startTx = tx;
    startTy = ty;
    viewport.classList.add('is-panning');
    viewport.setPointerCapture?.(event.pointerId);
  });
  viewport.addEventListener('pointermove', (event) => {
    if (!dragging) return;
    tx = startTx + event.clientX - startX;
    ty = startTy + event.clientY - startY;
    fitted = false;
    apply();
  });
  const endDrag = () => {
    dragging = false;
    viewport.classList.remove('is-panning');
  };
  viewport.addEventListener('pointerup', endDrag);
  viewport.addEventListener('pointercancel', endDrag);
  viewport.addEventListener('dblclick', () => {
    if (fitted) actualSize();
    else fit();
  });

  stage.querySelectorAll('[data-img]').forEach((button) => {
    button.addEventListener('click', () => {
      const action = button.dataset.img;
      if (action === 'zoom-in') zoomBy(1.2);
      if (action === 'zoom-out') zoomBy(1 / 1.2);
      if (action === 'fit') fit();
      if (action === 'actual') actualSize();
      if (action === 'rotate') {
        rotation = (rotation + 90) % 360;
        fit();
      }
      if (action === 'bg') {
        const order = ['checker', 'dark', 'light'];
        const current = order.indexOf(viewport.dataset.bg || 'checker');
        viewport.dataset.bg = order[(current + 1) % order.length];
      }
    });
  });

  const onKey = (event) => {
    if (event.defaultPrevented) return;
    const target = event.target;
    if (target && ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName)) return;
    if (event.key === '+' || event.key === '=') { event.preventDefault(); zoomBy(1.2); }
    else if (event.key === '-') { event.preventDefault(); zoomBy(1 / 1.2); }
    else if (event.key.toLowerCase() === 'f') { event.preventDefault(); fit(); }
    else if (event.key === '1') { event.preventDefault(); actualSize(); }
    else if (event.key.toLowerCase() === 'r') { event.preventDefault(); rotation = (rotation + 90) % 360; fit(); }
  };
  document.addEventListener('keydown', onKey);

  let resizeTimer = 0;
  const onResize = () => {
    window.clearTimeout(resizeTimer);
    resizeTimer = window.setTimeout(() => { if (fitted) fit(); }, 120);
  };
  const sizeObserver = new ResizeObserver(onResize);
  sizeObserver.observe(viewport);

  if (naturalW && naturalH) {
    // Metadata is available immediately; the browser still needs to decode.
    window.setTimeout(() => { if (!disposed && img.complete) fit(); }, 40);
  }

  return () => {
    disposed = true;
    document.removeEventListener('keydown', onKey);
    sizeObserver.disconnect();
    img.removeAttribute('src');
  };
}

/* ================================================================
   Video
   ================================================================ */

export async function renderVideo(stage, info, ctx) {
  const media = info.details?.media || {};
  stage.innerHTML = `
    <div class="video-viewer">
      <div class="video-frame">
        <video controls playsinline preload="metadata" src="${rawUrl(info.path)}" aria-label="${escapeHtml(info.name || '')}"></video>
        <div class="video-info" hidden></div>
      </div>
    </div>`;
  const video = $('video', stage);
  const infoBar = $('.video-info', stage);

  const updateInfo = () => {
    if (!infoBar) return;
    const bits = [];
    if (Number.isFinite(video.duration) && video.duration > 0) bits.push(formatDuration(video.duration));
    if (video.videoWidth && video.videoHeight) bits.push(`${video.videoWidth} × ${video.videoHeight}`);
    if (media.bitrate) bits.push(`${Math.round(media.bitrate / 1000)} kbps`);
    if (bits.length) {
      infoBar.hidden = false;
      infoBar.textContent = bits.join(' · ');
    }
  };
  video.addEventListener('loadedmetadata', updateInfo);

  video.addEventListener('error', () => {
    const code = video.error?.code;
    const message = code === 4
      ? '浏览器可能缺少此视频的编码解码器（例如 MKV / AVI / WMV 中的部分编码）。'
      : '视频无法加载或文件格式不受当前浏览器支持。';
    bindFailureActions(stage, info, ctx, { title: '视频无法播放', message: `${message} 可以交给系统播放器打开。` });
  });

  return () => {
    try { video.pause(); } catch (error) { /* ignore */ }
    video.removeAttribute('src');
    video.load();
  };
}

/* ================================================================
   Audio
   ================================================================ */

export async function renderAudio(stage, info, ctx) {
  const media = info.details?.media || {};
  const title = media.title || info.name?.replace(/\.[^.]+$/, '') || '未命名音频';
  const artist = media.artist || media.albumartist || '未知艺术家';
  const album = media.album || '';
  const tags = [
    album && `专辑 · ${album}`,
    media.date && String(media.date).slice(0, 4),
    media.genre,
    media.bitrate && `${Math.round(media.bitrate / 1000)} kbps`,
    media.sampleRate && `${Number(media.sampleRate) / 1000} kHz`,
    media.channels && `${media.channels} 声道`,
    media.container,
  ].filter(Boolean);

  stage.innerHTML = `
    <div class="audio-viewer">
      <div class="audio-card">
        <div class="audio-art">
          <div class="audio-disc"></div>
          <div class="audio-art-fallback">${icon('audio')}</div>
          <img alt="" hidden>
        </div>
        <div class="audio-body">
          <span class="audio-kicker">NOW PREVIEWING · ${escapeHtml((info.ext || 'AUDIO').toUpperCase())}</span>
          <h2 class="audio-title">${escapeHtml(title)}</h2>
          <div class="audio-artist">${escapeHtml(artist)}</div>
          <div class="audio-tags">${tags.map((tag) => `<span class="audio-tag">${escapeHtml(tag)}</span>`).join('')}</div>
          <div class="audio-wave-wrap" data-audio-wave>
            <canvas aria-label="音频波形"></canvas>
            <div class="audio-empty-wave">正在分析波形…</div>
          </div>
          <div class="audio-time-row"><span data-audio-current>0:00</span><span data-audio-duration>${media.durationLabel || '0:00'}</span></div>
          <div class="audio-controls">
            <button class="audio-play" data-audio-play title="播放 / 暂停" aria-label="播放">
              <svg class="icon icon-play"><use href="#i-play"></use></svg>
              <svg class="icon icon-pause"><use href="#i-pause"></use></svg>
            </button>
            <span class="audio-mini">${escapeHtml((media.codec || info.ext || '').toUpperCase())}${media.durationLabel ? ` · ${media.durationLabel}` : ''}</span>
            <span class="audio-volume">${icon('volume')}<input type="range" min="0" max="1" step="0.01" value="0.9" aria-label="音量"></span>
          </div>
          <audio preload="metadata" src="${rawUrl(info.path)}" hidden></audio>
        </div>
      </div>
    </div>`;

  const audio = $('audio', stage);
  const play = $('[data-audio-play]', stage);
  const waveWrap = $('[data-audio-wave]', stage);
  const canvas = $('canvas', stage);
  const emptyWave = $('.audio-empty-wave', stage);
  const currentLabel = $('[data-audio-current]', stage);
  const durationLabel = $('[data-audio-duration]', stage);
  const volume = $('input[type="range"]', stage);
  const art = $('.audio-art', stage);
  const artImg = $('.audio-art img', stage);
  let audioContext = null;
  let peaks = null;
  let coverObjectUrl = null;
  let disposed = false;

  audio.volume = 0.9;

  const setLabels = () => {
    if (currentLabel) currentLabel.textContent = formatDuration(audio.currentTime || 0);
    if (durationLabel) durationLabel.textContent = formatDuration(audio.duration || media.duration || 0) || '0:00';
  };
  audio.addEventListener('loadedmetadata', setLabels);
  audio.addEventListener('timeupdate', () => {
    setLabels();
    drawWave();
  });
  audio.addEventListener('play', () => play.classList.add('is-playing'));
  audio.addEventListener('pause', () => play.classList.remove('is-playing'));
  audio.addEventListener('ended', () => play.classList.remove('is-playing'));

  play.addEventListener('click', async () => {
    if (audio.paused) {
      try {
        await audio.play();
      } catch (error) {
        showAudioFallback('浏览器无法播放这个音频编码。');
      }
    } else {
      audio.pause();
    }
  });

  volume.addEventListener('input', () => { audio.volume = Number(volume.value); });

  function showAudioFallback(message) {
    ctx.toast(message, 'error');
    audio.hidden = false;
    audio.controls = true;
    audio.classList.add('audio-native-fallback');
    if (!stage.querySelector('.warn-strip')) {
      const warning = document.createElement('div');
      warning.className = 'warn-strip';
      warning.innerHTML = `${icon('warning')}<span>${escapeHtml(message)} 已切换为浏览器原生播放器，你仍可以下载原文件或使用系统播放器。</span>`;
      $('.audio-body', stage)?.prepend(warning);
    }
  }

  function drawWave() {
    if (!canvas || !peaks) return;
    const rect = canvas.getBoundingClientRect();
    if (!rect.width) return;
    const dpr = window.devicePixelRatio || 1;
    canvas.width = Math.round(rect.width * dpr);
    canvas.height = Math.round(rect.height * dpr);
    const context = canvas.getContext('2d');
    if (!context) return;
    context.setTransform(dpr, 0, 0, dpr, 0, 0);
    context.clearRect(0, 0, rect.width, rect.height);
    const progress = audio.duration ? audio.currentTime / audio.duration : 0;
    const barWidth = 2;
    const gap = 2;
    const count = Math.max(1, Math.floor(rect.width / (barWidth + gap)));
    const mid = rect.height / 2;
    for (let i = 0; i < count; i += 1) {
      const peak = peaks[Math.min(peaks.length - 1, Math.floor((i / count) * peaks.length))] || 0;
      const h = Math.max(2, peak * (rect.height - 10));
      const played = i / count <= progress;
      context.fillStyle = played ? 'rgba(215,255,99,.9)' : 'rgba(215,255,99,.22)';
      context.beginPath();
      const x = i * (barWidth + gap);
      const radius = 1;
      context.roundRect(x, mid - h / 2, barWidth, h, radius);
      context.fill();
    }
    const cursorX = progress * rect.width;
    context.strokeStyle = 'rgba(255,255,255,.16)';
    context.lineWidth = 1;
    context.beginPath();
    context.moveTo(cursorX, 4);
    context.lineTo(cursorX, rect.height - 4);
    context.stroke();
  }

  waveWrap.addEventListener('click', (event) => {
    if (!audio.duration) return;
    const rect = waveWrap.getBoundingClientRect();
    const ratio = clamp((event.clientX - rect.left) / rect.width, 0, 1);
    audio.currentTime = ratio * audio.duration;
    drawWave();
  });

  const resizeObserver = new ResizeObserver(() => drawWave());
  resizeObserver.observe(waveWrap);

  // Cover art
  fetch(coverUrl(info.path), { signal: ctx.signal })
    .then((response) => response.ok && response.status !== 204 ? response.blob() : null)
    .then((blob) => {
      if (!blob || disposed) return;
      coverObjectUrl = URL.createObjectURL(blob);
      artImg.src = coverObjectUrl;
      artImg.hidden = false;
      artImg.onload = () => {
        const fallback = $('.audio-art-fallback', stage);
        if (fallback) fallback.style.display = 'none';
        $('.audio-disc', stage)?.remove();
      };
    })
    .catch(() => {});

  // Waveform analysis. Add a hard size cap so loading a huge FLAC stays snappy.
  if (Number(info.size) <= 42 * 1024 * 1024 && (window.AudioContext || window.webkitAudioContext)) {
    try {
      const buffer = await fetchArrayBuffer(info.path, { signal: ctx.signal });
      if (!disposed) {
        audioContext = new (window.AudioContext || window.webkitAudioContext)();
        const decoded = await audioContext.decodeAudioData(buffer.slice(0));
        if (decoded && !disposed) {
          const data = decoded.getChannelData(0);
          const bins = 180;
          const block = Math.max(1, Math.floor(data.length / bins));
          peaks = [];
          for (let i = 0; i < bins; i += 1) {
            let max = 0;
            const from = i * block;
            const to = Math.min(data.length, from + block);
            for (let j = from; j < to; j += 7) {
              const val = Math.abs(data[j]);
              if (val > max) max = val;
            }
            peaks.push(Math.pow(max, 0.72));
          }
          if (emptyWave) emptyWave.remove();
          drawWave();
        }
      }
    } catch (error) {
      if (error.name !== 'AbortError' && emptyWave) {
        emptyWave.textContent = '波形分析不可用，播放不受影响';
      }
    }
  } else if (emptyWave) {
    emptyWave.textContent = '文件较大，已跳过波形分析';
  }

  audio.addEventListener('error', () => {
    showAudioFallback('浏览器无法解码此音频。');
  });

  return () => {
    disposed = true;
    resizeObserver.disconnect();
    try { audio.pause(); } catch (error) { /* ignore */ }
    audio.removeAttribute('src');
    audio.load();
    if (audioContext) audioContext.close().catch(() => {});
    if (coverObjectUrl) URL.revokeObjectURL(coverObjectUrl);
  };
}

/* ================================================================
   PDF
   ================================================================ */

export async function renderPdf(stage, info, ctx) {
  const pdf = info.details?.pdf || {};
  const pages = pdf.pages ? `${pdf.pages} 页` : 'PDF';
  stage.innerHTML = `
    <div class="pdf-viewer">
      <div class="pdf-statusbar">
        ${icon('pdf')}
        <span class="status-pill">${escapeHtml(pages)}</span>
        ${pdf.encrypted ? `<span class="status-pill">${icon('lock')} 已加密</span>` : ''}
        <span>${escapeHtml(info.kind || 'PDF 文档')} · ${formatBytes(info.size)}</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-pdf="external">${icon('external')}新窗口打开</button>
        <button class="tb-btn" data-pdf="download">${icon('download')}下载</button>
      </div>
      <iframe class="pdf-frame" title="${escapeHtml(info.name || 'PDF')}" src="${rawUrl(info.path)}#toolbar=1&navpanes=0&view=FitH"></iframe>
      <div class="pdf-loading" data-pdf-loading>
        <div class="loading-orb">${icon('pdf')}</div>
        <span>正在唤醒浏览器 PDF 引擎…</span>
      </div>
    </div>`;
  const frame = $('.pdf-frame', stage);
  const loading = $('[data-pdf-loading]', stage);
  frame.addEventListener('load', () => {
    loading?.classList.add('is-done');
    window.setTimeout(() => loading?.remove(), 900);
  });
  // Some Chromium builds don't fire load for the internal PDF viewer.
  window.setTimeout(() => loading?.classList.add('is-done'), 2200);
  stage.querySelector('[data-pdf="external"]')?.addEventListener('click', () => {
    window.open(rawUrl(info.path), '_blank', 'noopener');
  });
  stage.querySelector('[data-pdf="download"]')?.addEventListener('click', () => {
    window.location.href = ctx.downloadUrl(info.path);
  });
  return () => {
    try { frame.src = 'about:blank'; } catch (error) { /* ignore */ }
  };
}

/* ================================================================
   Code / plain text
   ================================================================ */

function highlightText(text, language) {
  const hljs = window.hljs;
  if (!hljs) return escapeHtml(text);
  try {
    if (language && language !== 'plaintext' && hljs.getLanguage(language)) {
      return hljs.highlight(text, { language, ignoreIllegals: true }).value;
    }
    if (text.length < 180000) {
      return hljs.highlightAuto(text).value;
    }
  } catch (error) {
    /* fall through */
  }
  return escapeHtml(text);
}

export function buildCodeViewer(stage, info, data, ctx, options = {}) {
  const content = String(data.content ?? '');
  const language = options.language || data.language || 'plaintext';
  const title = options.title || info.name || '文本';
  const note = options.note || '';
  const topActions = options.topActions || '';
  const sourceButtons = options.sourceButtons || '';
  const lineCount = content.split('\n').length;
  const highlighted = highlightText(content, language);
  const lineNumbers = Array.from({ length: lineCount }, (_, i) => i + 1).join('\n');
  const truncated = data.truncated;
  const encoding = data.encoding || '';
  const wrapDefault = localStorage.getItem('filelens.code.wrap') === '1';

  stage.innerHTML = `
    <div class="code-viewer ${wrapDefault ? 'is-wrapped' : ''}">
      <div class="code-toolbar">
        <span class="lang-mark">${icon('code')}${escapeHtml(language)}</span>
        <span class="meta">
          <span>${lineCount.toLocaleString('zh-CN')} 行</span>
          <span class="dot-sep"></span>
          <span>${formatBytes(data.size ?? info.size)}</span>
          ${encoding ? `<span class="dot-sep"></span><span>${escapeHtml(encoding)}</span>` : ''}
        </span>
        <span class="tb-spacer"></span>
        ${sourceButtons}
        <button class="tb-btn" data-code="wrap" title="自动换行">${icon('wrap')}换行</button>
        <button class="tb-btn" data-code="font-down" title="缩小字号">A−</button>
        <button class="tb-btn" data-code="font-up" title="放大字号">A+</button>
        <button class="tb-btn" data-code="copy">${icon('copy')}复制</button>
        ${topActions}
      </div>
      ${truncated ? `<div class="warn-strip">${icon('warning')}<span>文件较大，预览只读取了前 ${formatBytes(data.bytes || 0)}。下载原文件或使用原生应用可查看完整内容。</span></div>` : ''}
      ${note ? `<div class="warn-strip">${icon('info')}<span>${escapeHtml(note)}</span></div>` : ''}
      <div class="code-scroll">
        <div class="code-gutter">${lineNumbers}</div>
        <pre class="code-pre"><code class="hljs">${highlighted}</code></pre>
      </div>
      <div class="code-status">
        <span>${escapeHtml(encoding || '文本')}</span>
        <span class="tb-spacer"></span>
        <span>${truncated ? '<span class="warn">内容已截断</span>' : '完整预览'}</span>
        <span>·</span>
        <span>${escapeHtml(language)}</span>
      </div>
    </div>`;

  const viewer = $('.code-viewer', stage);
  const scroll = $('.code-scroll', stage);
  let fontSize = Number(localStorage.getItem('filelens.code.font') || 12.2);
  const applyFont = () => {
    fontSize = clamp(fontSize, 9, 22);
    scroll.style.fontSize = `${fontSize}px`;
    localStorage.setItem('filelens.code.font', String(fontSize));
  };
  applyFont();
  if (wrapDefault) {
    viewer.classList.add('is-wrapped');
    stage.querySelector('[data-code="wrap"]')?.classList.add('is-active');
  }
  stage.querySelector('[data-code="wrap"]')?.addEventListener('click', (event) => {
    const wrapped = viewer.classList.toggle('is-wrapped');
    event.currentTarget.classList.toggle('is-active', wrapped);
    localStorage.setItem('filelens.code.wrap', wrapped ? '1' : '0');
  });
  stage.querySelector('[data-code="font-up"]')?.addEventListener('click', () => { fontSize += 1; applyFont(); });
  stage.querySelector('[data-code="font-down"]')?.addEventListener('click', () => { fontSize -= 1; applyFont(); });
  stage.querySelector('[data-code="copy"]')?.addEventListener('click', async () => {
    if (await copyText(content)) ctx.toast('内容已复制');
    else ctx.toast('复制失败', 'error');
  });
  if (typeof options.onMount === 'function') options.onMount(stage, viewer);
  return () => {};
}

export async function renderCode(stage, info, ctx) {
  const data = await fetchTextFile(info.path, { signal: ctx.signal });
  if (data.binary) {
    bindFailureActions(stage, info, ctx, {
      title: '这看起来是二进制文件',
      message: '它没有可显示的文本内容。FileLens 已识别文件类型，但不适合用文本方式打开。',
    });
    return;
  }
  return buildCodeViewer(stage, info, data, ctx);
}

/* ================================================================
   JSON / JSONL
   ================================================================ */

function jsonValueNode(value, key) {
  const row = document.createElement('div');
  row.className = 'json-row';
  const indent = document.createElement('span');
  indent.className = 'json-arrow';
  row.appendChild(indent);
  if (key !== undefined) {
    const k = document.createElement('span');
    k.className = 'json-key';
    k.textContent = String(key);
    row.appendChild(k);
  }
  let cls = 'json-null';
  let text = 'null';
  if (typeof value === 'string') { cls = 'json-string'; text = JSON.stringify(value); }
  else if (typeof value === 'number') { cls = 'json-number'; text = String(value); }
  else if (typeof value === 'boolean') { cls = 'json-bool'; text = String(value); }
  else if (value === null) { cls = 'json-null'; text = 'null'; }
  const val = document.createElement('span');
  val.className = cls;
  val.textContent = text;
  val.title = '点击复制值';
  val.addEventListener('click', (event) => {
    event.stopPropagation();
    copyText(typeof value === 'string' ? value : JSON.stringify(value));
  });
  row.appendChild(val);
  return row;
}

function buildJsonTree(root) {
  let budget = 4200;
  const tree = document.createElement('div');
  tree.className = 'json-tree';

  const makeNode = (key, value, depth) => {
    const node = document.createElement('div');
    node.className = 'json-node';
    const isObject = value !== null && typeof value === 'object';
    if (!isObject) {
      node.appendChild(jsonValueNode(value, key));
      return node;
    }
    const isArray = Array.isArray(value);
    const entries = isArray ? value.map((v, i) => [String(i), v]) : Object.entries(value);
    if (depth < 2) node.classList.add('is-open');
    const row = document.createElement('div');
    row.className = 'json-row';
    const arrow = document.createElement('span');
    arrow.className = 'json-arrow';
    arrow.innerHTML = icon('chevron-right');
    arrow.addEventListener('click', (event) => {
      event.stopPropagation();
      node.classList.toggle('is-open');
    });
    row.appendChild(arrow);
    if (key !== undefined) {
      const k = document.createElement('span');
      k.className = 'json-key';
      k.textContent = key;
      row.appendChild(k);
    }
    const brace = document.createElement('span');
    brace.className = 'json-brace';
    brace.textContent = isArray ? '[' : '{';
    row.appendChild(brace);
    const count = document.createElement('span');
    count.className = 'json-count';
    count.textContent = `${entries.length} ${isArray ? 'items' : 'keys'}`;
    row.appendChild(count);
    node.appendChild(row);

    const children = document.createElement('div');
    children.className = 'json-children';
    const maxChildren = Math.max(0, Math.min(entries.length, budget));
    for (let i = 0; i < maxChildren; i += 1) {
      budget -= 1;
      if (budget <= 0) break;
      const [childKey, childValue] = entries[i];
      children.appendChild(makeNode(isArray ? Number(childKey) : childKey, childValue, depth + 1));
    }
    if (maxChildren < entries.length) {
      const more = document.createElement('button');
      more.className = 'json-more';
      more.textContent = `还有 ${entries.length - maxChildren} 项未展开`;
      more.addEventListener('click', () => {
        more.textContent = '节点过多，建议查看原始内容';
        more.disabled = true;
      });
      children.appendChild(more);
    }
    node.appendChild(children);
    const closeRow = document.createElement('div');
    closeRow.className = 'json-row';
    const close = document.createElement('span');
    close.className = 'json-brace';
    close.textContent = isArray ? ']' : '}';
    closeRow.appendChild(close);
    node.appendChild(closeRow);
    return node;
  };

  tree.appendChild(makeNode(undefined, root, 0));
  return tree;
}

function jsonlTable(rows) {
  const columns = [];
  for (const row of rows) {
    for (const key of Object.keys(row)) {
      if (!columns.includes(key)) columns.push(key);
    }
    if (columns.length > 60) break;
  }
  const wrap = document.createElement('div');
  wrap.className = 'data-table-scroll';
  const table = document.createElement('table');
  table.className = 'data-table';
  const thead = document.createElement('thead');
  const htr = document.createElement('tr');
  columns.forEach((column) => {
    const th = document.createElement('th');
    th.textContent = column;
    htr.appendChild(th);
  });
  thead.appendChild(htr);
  table.appendChild(thead);
  const tbody = document.createElement('tbody');
  for (const row of rows.slice(0, 1000)) {
    const tr = document.createElement('tr');
    columns.forEach((column) => {
      const td = document.createElement('td');
      const value = row[column];
      if (value === null || value === undefined) {
        td.textContent = 'null';
        td.className = 'null-cell';
      } else if (typeof value === 'object') {
        td.textContent = JSON.stringify(value);
      } else {
        td.textContent = String(value);
      }
      td.title = td.textContent;
      tr.appendChild(td);
    });
    tbody.appendChild(tr);
  }
  table.appendChild(tbody);
  wrap.appendChild(table);
  return { wrap, columns };
}

export async function renderJson(stage, info, ctx) {
  const data = await fetchTextFile(info.path, { signal: ctx.signal });
  if (data.binary) {
    bindFailureActions(stage, info, ctx, { title: '无法解析 JSON', message: '文件不是 UTF-8/文本格式。' });
    return;
  }
  if (info.mode === 'jsonl') {
    const lines = data.content.split(/\r?\n/).filter((line) => line.trim());
    const parsed = [];
    let allObjects = true;
    for (const line of lines.slice(0, 1000)) {
      try {
        const value = JSON.parse(line);
        if (!value || typeof value !== 'object' || Array.isArray(value)) { allObjects = false; break; }
        parsed.push(value);
      } catch (error) {
        allObjects = false;
        break;
      }
    }
    stage.innerHTML = `<div class="json-viewer">
      <div class="json-toolbar">
        <span class="tb-title">${icon('data')}JSON Lines</span>
        <span class="tb-note">${lines.length.toLocaleString('zh-CN')} 条记录</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-json="raw">${icon('code')}原始文本</button>
        <button class="tb-btn" data-json="copy">${icon('copy')}复制</button>
      </div>
      <div class="json-scroll" data-json-body></div>
    </div>`;
    const body = $('[data-json-body]', stage);
    if (allObjects && parsed.length) {
      const { wrap } = jsonlTable(parsed);
      body.style.padding = '0';
      body.appendChild(wrap);
    } else {
      body.innerHTML = `<div class="json-error">部分行不是有效的 JSON 对象，已显示原始文本。</div>`;
      const pre = document.createElement('pre');
      pre.className = 'code-pre';
      pre.style.padding = '8px 0';
      pre.innerHTML = `<code class="hljs">${highlightText(data.content, 'json')}</code>`;
      body.appendChild(pre);
    }
    const showRaw = () => {
      buildCodeViewer(stage, info, data, ctx, {
        language: 'json',
        title: info.name,
        topActions: `<button class="tb-btn" data-json-back>${icon('arrow-left')}表格</button>`,
        onMount: (host) => host.querySelector('[data-json-back]')?.addEventListener('click', () => renderJson(stage, info, ctx)),
      });
    };
    stage.querySelector('[data-json="raw"]')?.addEventListener('click', showRaw);
    stage.querySelector('[data-json="copy"]')?.addEventListener('click', async () => {
      if (await copyText(data.content)) ctx.toast('JSON Lines 已复制');
    });
    return;
  }

  let parsed;
  try {
    parsed = JSON.parse(data.content);
  } catch (error) {
    stage.innerHTML = `<div class="json-viewer">
      <div class="json-toolbar">
        <span class="tb-title">${icon('data')}JSON</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-json="copy">${icon('copy')}复制</button>
      </div>
      <div class="json-scroll">
        <div class="json-error">JSON 解析失败：${escapeHtml(error.message)}</div>
        <pre class="code-pre" style="padding:0"><code class="hljs">${highlightText(data.content, 'json')}</code></pre>
      </div>
    </div>`;
    stage.querySelector('[data-json="copy"]')?.addEventListener('click', async () => {
      if (await copyText(data.content)) ctx.toast('内容已复制');
    });
    return;
  }

  stage.innerHTML = `<div class="json-viewer">
    <div class="json-toolbar">
      <span class="tb-title">${icon('data')}JSON</span>
      <span class="tb-note">${data.truncated ? '内容已截断' : '结构预览'}</span>
      <span class="tb-spacer"></span>
      <button class="tb-btn" data-json="expand">${icon('maximize')}全部展开</button>
      <button class="tb-btn" data-json="collapse">${icon('list')}全部折叠</button>
      <button class="tb-btn" data-json="raw">${icon('code')}原始</button>
      <button class="tb-btn" data-json="copy">${icon('copy')}复制</button>
    </div>
    <div class="json-scroll" data-json-body></div>
  </div>`;
  const body = $('[data-json-body]', stage);
  body.appendChild(buildJsonTree(parsed));
  stage.querySelector('[data-json="expand"]')?.addEventListener('click', () => {
    stage.querySelectorAll('.json-node').forEach((node) => node.classList.add('is-open'));
  });
  stage.querySelector('[data-json="collapse"]')?.addEventListener('click', () => {
    stage.querySelectorAll('.json-node').forEach((node) => node.classList.remove('is-open'));
    stage.querySelector('.json-node')?.classList.add('is-open');
  });
  stage.querySelector('[data-json="raw"]')?.addEventListener('click', () => {
    buildCodeViewer(stage, info, data, ctx, {
      language: 'json',
      title: info.name,
      topActions: `<button class="tb-btn" data-json-back>${icon('arrow-left')}结构</button>`,
      onMount: (host) => host.querySelector('[data-json-back]')?.addEventListener('click', () => renderJson(stage, info, ctx)),
    });
  });
  stage.querySelector('[data-json="copy"]')?.addEventListener('click', async () => {
    if (await copyText(data.content)) ctx.toast('JSON 已复制');
  });
}

/* ================================================================
   Markdown
   ================================================================ */

function countWords(text) {
  const cjk = (text.match(/[\u3400-\u9fff]/g) || []).length;
  const latin = (text.match(/[A-Za-z0-9]+/g) || []).length;
  return cjk + latin;
}

export async function renderMarkdown(stage, info, ctx) {
  const data = await fetchTextFile(info.path, { signal: ctx.signal });
  if (data.binary) {
    bindFailureActions(stage, info, ctx, { title: '无法读取 Markdown', message: '文件不是有效的文本编码。' });
    return;
  }
  const source = data.content;
  const baseDir = dirname(info.path);
  stage.innerHTML = `
    <div class="markdown-viewer">
      <div class="md-toolbar">
        <button class="tb-btn is-active" data-md="read">${icon('eye')}阅读</button>
        <button class="tb-btn" data-md="source">${icon('code')}源码</button>
        <span class="tb-spacer"></span>
        <span class="tb-note">${countWords(source).toLocaleString('zh-CN')} 字${data.truncated ? ' · 已截断' : ''}</span>
        <button class="tb-btn" data-md="copy">${icon('copy')}复制</button>
      </div>
      <div class="md-scroll" data-md-scroll>
        <article class="markdown-paper"><div class="md-prose" data-md-body></div></article>
      </div>
    </div>`;

  const body = $('[data-md-body]', stage);
  let html = '';
  try {
    const marked = window.marked;
    if (marked?.parse) html = marked.parse(source, { gfm: true, breaks: false });
    else html = `<p>${escapeHtml(source)}</p>`;
  } catch (error) {
    html = `<p>${escapeHtml(source)}</p>`;
  }
  const sanitized = window.DOMPurify
    ? window.DOMPurify.sanitize(html, { ADD_ATTR: ['target', 'rel'], FORBID_TAGS: ['script', 'iframe', 'object', 'embed', 'form'] })
    : html;
  body.innerHTML = sanitized;

  const headings = [...body.querySelectorAll('h1, h2, h3')];
  headings.forEach((heading, index) => {
    if (!heading.id) heading.id = `fl-md-${index + 1}`;
  });
  if (headings.length >= 3) {
    const toc = document.createElement('aside');
    toc.className = 'md-toc';
    toc.innerHTML = '<strong>本文目录</strong>';
    headings.slice(0, 14).forEach((heading) => {
      const link = document.createElement('a');
      link.href = `#${heading.id}`;
      link.textContent = heading.textContent;
      link.className = `lvl-${heading.tagName.slice(1)}`;
      toc.appendChild(link);
    });
    body.prepend(toc);
  }

  body.querySelectorAll('img').forEach((img) => {
    const src = img.getAttribute('src') || '';
    if (/^https?:/i.test(src) || /^data:/i.test(src) || /^blob:/i.test(src)) {
      img.setAttribute('loading', 'lazy');
      img.setAttribute('referrerpolicy', 'no-referrer');
      return;
    }
    const local = resolveLocalHref(baseDir, src);
    if (local) img.src = rawUrl(local);
  });
  body.querySelectorAll('a[href]').forEach((anchor) => {
    const href = anchor.getAttribute('href') || '';
    if (/^https?:/i.test(href)) {
      anchor.setAttribute('target', '_blank');
      anchor.setAttribute('rel', 'noopener noreferrer');
    } else if (!href.startsWith('#') && !href.startsWith('mailto:')) {
      const local = resolveLocalHref(baseDir, href);
      if (local) {
        anchor.addEventListener('click', (event) => {
          event.preventDefault();
          ctx.openPath?.(local);
        });
      }
    }
  });
  body.querySelectorAll('pre code').forEach((block) => {
    if (window.hljs) {
      try { window.hljs.highlightElement(block); } catch (error) { /* ignore */ }
    }
  });

  const showSource = () => {
    buildCodeViewer(stage, info, data, ctx, {
      language: 'markdown',
      title: `${info.name} · 源码`,
      topActions: `<button class="tb-btn" data-md-back>${icon('eye')}阅读</button>`,
      onMount: (host) => host.querySelector('[data-md-back]')?.addEventListener('click', () => renderMarkdown(stage, info, ctx)),
    });
  };
  stage.querySelector('[data-md="source"]')?.addEventListener('click', showSource);
  stage.querySelector('[data-md="read"]')?.addEventListener('click', () => {});
  stage.querySelector('[data-md="copy"]')?.addEventListener('click', async () => {
    if (await copyText(source)) ctx.toast('Markdown 已复制');
  });
}

/* ================================================================
   HTML
   ================================================================ */

export async function renderHtml(stage, info, ctx) {
  const data = await fetchTextFile(info.path, { signal: ctx.signal });
  if (data.binary) {
    bindFailureActions(stage, info, ctx, { title: '无法读取网页', message: '文件不是有效的文本编码。' });
    return;
  }
  const source = data.content;
  const baseDir = dirname(info.path);
  stage.innerHTML = `
    <div class="html-viewer">
      <div class="html-toolbar">
        <button class="tb-btn is-active" data-htmlmode="preview">${icon('eye')}渲染</button>
        <button class="tb-btn" data-htmlmode="source">${icon('code')}源码</button>
        <span class="tb-spacer"></span>
        <span class="tb-note" data-html-note></span>
      </div>
      <div class="html-scroll">
        <div class="html-paper">
          <div class="html-host" data-html-host></div>
        </div>
      </div>
    </div>`;
  let allowRemote = false;
  const host = $('[data-html-host]', stage);
  const note = $('[data-html-note]', stage);

  const mount = () => {
    const mounted = mountShadow(host, source, {
      baseDir,
      allowRemote,
      css: `.fl-shadow-body { padding: 34px 42px; min-height: 100%; }`,
    });
    if (mounted.blockedRemote) {
      const warn = document.createElement('div');
      warn.className = 'warn-strip';
      warn.innerHTML = `${icon('warning')}<span>已拦截 ${mounted.blockedRemote} 个远程资源。页面中的脚本与表单也已被禁用。</span><button class="tb-btn" data-html-allow>${icon('external')}加载远程资源</button>`;
      $('.html-scroll', stage)?.prepend(warn);
      warn.querySelector('[data-html-allow]')?.addEventListener('click', () => {
        allowRemote = true;
        warn.remove();
        remount();
        ctx.toast('将按网页要求加载远程图片');
      });
    }
    if (mounted.blockedStyles) {
      if (note) note.textContent = `已隔离 ${mounted.blockedStyles} 个外链样式表`;
    }
  };
  const remount = () => {
    host.shadowRoot?.replaceChildren();
    mount();
  };
  mount();

  const showSource = () => {
    buildCodeViewer(stage, info, data, ctx, {
      language: 'xml',
      title: `${info.name} · 源码`,
      topActions: `<button class="tb-btn" data-html-back>${icon('eye')}渲染</button>`,
      onMount: (viewer) => viewer.querySelector('[data-html-back]')?.addEventListener('click', () => renderHtml(stage, info, ctx)),
    });
  };
  stage.querySelector('[data-htmlmode="source"]')?.addEventListener('click', showSource);
}

/* ================================================================
   Subtitle
   ================================================================ */

function parseCues(text, ext) {
  const normalized = text.replace(/\r\n/g, '\n').replace(/\r/g, '\n');
  const cues = [];
  if (ext === 'ass' || ext === 'ssa') {
    for (const line of normalized.split('\n')) {
      if (!/^Dialogue:\s*/i.test(line)) continue;
      const parts = line.split(',');
      if (parts.length < 10) continue;
      const start = parts[1];
      const end = parts[2];
      const body = parts.slice(9).join(',').replace(/\{[^}]*\}/g, '').replace(/\\N/gi, '\n').replace(/\\n/g, '\n');
      cues.push({ start, end, text: body.trim() });
    }
    return cues;
  }
  const blocks = normalized.split(/\n{2,}/);
  for (const block of blocks) {
    const lines = block.split('\n').filter((line) => line.trim() !== '');
    if (!lines.length) continue;
    let timeIndex = lines.findIndex((line) => line.includes('-->'));
    if (timeIndex < 0) continue;
    const [start, endRaw] = lines[timeIndex].split('-->');
    const end = endRaw?.trim().split(/\s+/)[0] || '';
    cues.push({
      start: start.trim(),
      end,
      text: lines.slice(timeIndex + 1).join('\n').replace(/<[^>]+>/g, ''),
    });
  }
  return cues;
}

function cueSeconds(value) {
  const match = String(value).match(/(\d+):(\d+)(?::(\d+))?[.,](\d+)/);
  if (!match) return 0;
  const a = Number(match[1]);
  const b = Number(match[2]);
  const c = Number(match[3] || 0);
  const ms = Number(match[4]);
  if (match[3] !== undefined) return a * 3600 + b * 60 + c + ms / 1000;
  return a * 60 + b + ms / 1000;
}

export async function renderSubtitle(stage, info, ctx) {
  const data = await fetchTextFile(info.path, { signal: ctx.signal });
  if (data.binary) {
    bindFailureActions(stage, info, ctx, { title: '无法读取字幕', message: '文件不是有效的文本编码。' });
    return;
  }
  const cues = parseCues(data.content, info.ext);
  const last = cues.length ? cueSeconds(cues[cues.length - 1].end) : 0;
  stage.innerHTML = `
    <div class="subtitle-viewer">
      <div class="subtitle-toolbar">
        <span class="tb-title">${icon('subtitle')}${escapeHtml((info.ext || 'SRT').toUpperCase())} 字幕</span>
        <span class="tb-note">${cues.length} 条 · ${formatDuration(last)}</span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-sub="copy">${icon('copy')}复制文本</button>
        <button class="tb-btn" data-sub="source">${icon('code')}源码</button>
      </div>
      <div class="subtitle-scroll">
        <div class="subtitle-paper">
          <h2>${escapeHtml(info.name?.replace(/\.[^.]+$/, '') || '字幕')}</h2>
          <div class="subtitle-meta"><span>${cues.length} 条字幕</span><span>·</span><span>${escapeHtml(data.encoding || '')}</span></div>
          ${cues.length ? `<div class="cue-list">${cues.map((cue) => `
            <div class="cue">
              <span class="cue-time">${escapeHtml(cue.start)}</span>
              <span class="cue-text">${escapeHtml(cue.text)}</span>
            </div>`).join('')}</div>` : '<p class="md-empty">没有识别到标准时间轴。可以切换到源码查看原始内容。</p>'}
        </div>
      </div>
    </div>`;
  stage.querySelector('[data-sub="copy"]')?.addEventListener('click', async () => {
    const text = cues.map((cue) => cue.text).join('\n');
    if (await copyText(text)) ctx.toast('字幕文本已复制');
  });
  stage.querySelector('[data-sub="source"]')?.addEventListener('click', () => {
    buildCodeViewer(stage, info, data, ctx, {
      language: info.ext === 'vtt' ? 'xml' : 'plaintext',
      title: `${info.name} · 源码`,
      topActions: `<button class="tb-btn" data-sub-back>${icon('chevron-left')}返回</button>`,
      onMount: (host) => host.querySelector('[data-sub-back]')?.addEventListener('click', () => renderSubtitle(stage, info, ctx)),
    });
  });
}
