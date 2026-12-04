import { rawUrl } from '../api.js';
import {
  dirname,
  escapeHtml,
  formatBytes,
  icon,
  resolveLocalHref,
} from '../util.js';

let viewerModulePromise = null;

function loadViewerModule() {
  if (!viewerModulePromise) {
    viewerModulePromise = import('/vendor/model-viewer.js').catch((error) => {
      viewerModulePromise = null;
      throw error;
    });
  }
  return viewerModulePromise;
}

function number(value) {
  const n = Number(value);
  if (!Number.isFinite(n)) return '—';
  if (Math.abs(n) >= 1000000) return `${(n / 1000000).toFixed(2)}M`;
  if (Math.abs(n) >= 1000) return n.toLocaleString('zh-CN', { maximumFractionDigits: 0 });
  return n.toLocaleString('zh-CN', { maximumFractionDigits: 2 });
}

function dimensionText(stats) {
  if (!Array.isArray(stats.dimensions) || stats.dimensions.length !== 3) return '—';
  return stats.dimensions.map((value) => number(value)).join(' × ');
}

export async function renderModel(stage, info, ctx) {
  const ext = String(info.ext || '').toLowerCase();
  const format = ext ? ext.toUpperCase() : '3D';
  const baseDir = dirname(info.path);

  stage.innerHTML = `
    <div class="model-viewer">
      <div class="viewer-topbar model-toolbar">
        <span class="tb-title">${icon('cube')}3D 模型<span class="model-format">${escapeHtml(format)}</span></span>
        <span class="tb-spacer"></span>
        <button class="tb-btn" data-model-action="reset">${icon('fit')}适配视图</button>
        <button class="tb-btn" data-model-action="download">${icon('download')}下载</button>
      </div>
      <div class="model-viewport" data-model-viewport data-model-bg="studio">
        <div class="model-canvas-host" data-model-canvas></div>

        <div class="model-loading" data-model-loading>
          <div class="loading-orb">${icon('cube')}</div>
          <div class="loading-copy">
            <strong>${escapeHtml(info.name || '3D 模型')}</strong>
            <span data-model-status>正在启动三维引擎…</span>
            <div class="loading-bar"></div>
          </div>
          <div class="model-progress"><span data-model-progress></span></div>
        </div>

        <section class="model-stats" data-model-stats hidden>
          <div class="model-stats-head">
            <span class="eyebrow">GEOMETRY</span>
            <strong data-model-format>${escapeHtml(format)}</strong>
          </div>
          <dl class="model-stat-grid">
            <dt>尺寸</dt><dd data-model-dims>—</dd>
            <dt>三角面</dt><dd data-model-triangles>—</dd>
            <dt>顶点</dt><dd data-model-vertices>—</dd>
            <dt>网格 / 材质</dt><dd data-model-parts>—</dd>
            <dt>动画</dt><dd data-model-clips>—</dd>
          </dl>
          <div class="model-units" data-model-units></div>
        </section>

        <div class="model-axis" data-model-axis>Z↑</div>
        <div class="model-hint">拖动旋转 · 滚轮缩放 · 右键平移</div>

        <div class="model-controls" role="toolbar" aria-label="三维视图控制">
          <button class="model-tool is-active" data-model-action="grid" title="显示/隐藏网格">${icon('grid')}</button>
          <button class="model-tool" data-model-action="wireframe" title="线框模式">${icon('wireframe')}</button>
          <button class="model-tool" data-model-action="rotate" title="自动旋转">${icon('rotate')}</button>
          <span class="model-tool-sep"></span>
          <button class="model-tool model-axis-toggle" data-model-action="axis" title="切换 Z 轴 / Y 轴向上">Z↑</button>
          <button class="model-tool" data-model-action="background" title="切换背景">${icon('image')}</button>
          <button class="model-tool" data-model-action="reset" title="重置视角">${icon('fit')}</button>
        </div>

        <div class="model-anim" data-model-anim hidden>
          <button class="model-play" data-model-action="play" title="播放/暂停动画" aria-label="播放/暂停动画">
            <svg class="icon icon-pause"><use href="#i-pause"></use></svg>
            <svg class="icon icon-play"><use href="#i-play"></use></svg>
          </button>
          <select data-model-clip aria-label="动画片段"></select>
        </div>
      </div>
    </div>`;

  const viewport = stage.querySelector('[data-model-viewport]');
  const canvasHost = stage.querySelector('[data-model-canvas]');
  const loading = stage.querySelector('[data-model-loading]');
  const status = stage.querySelector('[data-model-status]');
  const progress = stage.querySelector('[data-model-progress]');
  const statsBox = stage.querySelector('[data-model-stats]');
  const animBox = stage.querySelector('[data-model-anim]');
  const clipSelect = stage.querySelector('[data-model-clip]');
  const playButton = stage.querySelector('[data-model-action="play"]');
  const state = {
    grid: true,
    wireframe: false,
    rotate: false,
    axis: null,
    background: 'studio',
    playing: true,
  };
  let viewer = null;
  let disposed = false;

  function setProgress(ratio) {
    if (!progress) return;
    progress.style.width = `${Math.max(0, Math.min(1, ratio)) * 100}%`;
  }

  function updateStats(stats) {
    if (!stats || disposed) return;
    stage.querySelector('[data-model-format]').textContent = stats.format || format;
    stage.querySelector('[data-model-dims]').textContent = dimensionText(stats);
    stage.querySelector('[data-model-triangles]').textContent = stats.triangles ? number(stats.triangles) : '—';
    stage.querySelector('[data-model-vertices]').textContent = stats.vertices ? number(stats.vertices) : '—';
    stage.querySelector('[data-model-parts]').textContent = `${number(stats.meshes)} / ${number(stats.materials)}`;
    stage.querySelector('[data-model-clips]').textContent = stats.clips?.length ? `${stats.clips.length} 段` : '—';
    stage.querySelector('[data-model-units]').textContent = stats.units
      ? `尺寸单位：${stats.units} · 按文件原始单位显示`
      : '尺寸按文件原始坐标显示 · 无单位声明';
    statsBox.hidden = false;
    if (stats.clips?.length) {
      animBox.hidden = false;
      if (!clipSelect.options.length) {
        clipSelect.innerHTML = stats.clips.map((clip, index) => `<option value="${index}">${escapeHtml(clip.name)}</option>`).join('');
      }
      updatePlayButton();
    }
    state.axis = Boolean(stats.zUp);
    updateAxisUi();
  }

  function updatePlayButton() {
    if (!playButton) return;
    playButton.classList.toggle('is-playing', state.playing);
    playButton.title = state.playing ? '暂停动画' : '播放动画';
    playButton.setAttribute('aria-label', playButton.title);
  }

  function updateAxisUi() {
    const axis = state.axis ? 'Z↑' : 'Y↑';
    stage.querySelectorAll('[data-model-action="axis"]').forEach((button) => {
      button.textContent = axis;
      button.title = state.axis ? '当前 Z 轴向上 · 点击切换为 Y 轴' : '当前 Y 轴向上 · 点击切换为 Z 轴';
      button.classList.toggle('is-active', state.axis);
    });
    const badge = stage.querySelector('[data-model-axis]');
    if (badge) badge.textContent = axis;
  }

  stage.querySelectorAll('[data-model-action]').forEach((button) => {
    button.addEventListener('click', async () => {
      const action = button.dataset.modelAction;
      if (!viewer && action !== 'download') return;
      if (action === 'reset') {
        viewer?.fitView();
      } else if (action === 'download') {
        window.location.href = ctx.downloadUrl(info.path);
      } else if (action === 'grid') {
        state.grid = !state.grid;
        viewer.setGrid(state.grid);
        button.classList.toggle('is-active', state.grid);
      } else if (action === 'wireframe') {
        state.wireframe = !state.wireframe;
        viewer.setWireframe(state.wireframe);
        button.classList.toggle('is-active', state.wireframe);
      } else if (action === 'rotate') {
        state.rotate = !state.rotate;
        viewer.setAutoRotate(state.rotate);
        button.classList.toggle('is-active', state.rotate);
      } else if (action === 'axis') {
        state.axis = !state.axis;
        viewer.setZUp(state.axis);
        updateAxisUi();
      } else if (action === 'background') {
        const modes = ['studio', 'dark', 'light'];
        state.background = modes[(modes.indexOf(state.background) + 1) % modes.length];
        viewport.dataset.modelBg = state.background;
        viewer.setBackground(state.background);
        button.classList.toggle('is-active', state.background !== 'studio');
      } else if (action === 'play') {
        state.playing = !state.playing;
        viewer.setPlaying(state.playing);
        updatePlayButton();
      }
    });
  });

  clipSelect.addEventListener('change', () => {
    if (!viewer) return;
    viewer.setClip(Number(clipSelect.value));
    state.playing = true;
    updatePlayButton();
  });

  const resolveAsset = (relative) => {
    if (!relative) return null;
    let value = String(relative).trim();
    if (!value) return null;
    if (/^(data:|blob:|https?:|\/\/)/i.test(value)) return value;
    value = value.replace(/^filelens-resource[\\/]/, '').replace(/\\/g, '/');
    const marker = value.lastIndexOf('filelens-resource/');
    if (marker >= 0) value = value.slice(marker + 'filelens-resource/'.length);
    try { value = decodeURIComponent(value); } catch (error) { /* keep */ }
    const local = resolveLocalHref(baseDir, value);
    return local ? rawUrl(local) : null;
  };

  try {
    const { createModelViewer } = await loadViewerModule();
    if (disposed) return () => {};
    viewer = createModelViewer(canvasHost, {
      url: rawUrl(info.path),
      ext,
      name: info.name,
      signal: ctx.signal,
      resolveAsset,
      onStatus: (message) => {
        if (status && !disposed) status.textContent = message;
      },
      onProgress: ({ ratio, total }) => {
        if (disposed) return;
        setProgress(ratio);
        if (status && total) status.textContent = `正在读取模型 · ${formatBytes(total * ratio)} / ${formatBytes(total)}`;
      },
      onStats: updateStats,
    });
    setProgress(0);
    status.textContent = '正在读取模型…';
    await viewer.load();
    if (disposed) {
      viewer.dispose();
      return () => {};
    }
    loading.classList.add('is-done');
    window.setTimeout(() => { if (!disposed) loading.remove(); }, 450);
    if (!viewer.getStats()?.clips?.length) animBox.hidden = true;
  } catch (error) {
    if (viewer) {
      try { viewer.dispose(); } catch (disposeError) { /* ignore */ }
      viewer = null;
    }
    if (error?.name === 'AbortError' || disposed) return () => {};
    const message = /webgl|context/i.test(String(error?.message || ''))
      ? '当前浏览器无法创建 WebGL 上下文。请开启硬件加速，或更新 Chrome / Edge 后重试。'
      : (error?.message || '无法加载这个 3D 模型');
    throw new Error(message, { cause: error });
  }

  return () => {
    disposed = true;
    if (viewer) {
      try { viewer.dispose(); } catch (error) { /* ignore */ }
      viewer = null;
    }
  };
}
