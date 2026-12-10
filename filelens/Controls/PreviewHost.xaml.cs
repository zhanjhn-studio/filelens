using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using filelens.Models;
using filelens.Services;

namespace filelens.Controls;

/// <summary>
/// Renders any PreviewResult into the preview surface. Built as a UserControl
/// so the many structured formats (tables, timelines, archives) can be
/// composed in code while keeping MainPage.xaml small.
/// </summary>
public sealed partial class PreviewHost : UserControl
{
    private static readonly FontFamily Mono = new("Consolas, Cascadia Mono, monospace");

    private WebView2? _webView;
    private MediaPlayerElement? _media;
    private Windows.Media.Playback.MediaPlayer? _player;

    /// <summary>True while the viewer keeps the picture fitted to the panel.</summary>
    private bool _imageFitMode;

    public PreviewHost()
    {
        InitializeComponent();
    }

    public async Task RenderAsync(PreviewResult? result)
    {
        ReleaseMedia();
        if (_webView is not null)
        {
            try { _webView.Close(); } catch { }
            _webView = null;
        }
        HostRoot.Children.Clear();
        if (result is null) return;

        try
        {
            UIElement? content = result.Kind switch
            {
                PreviewKind.Image => await BuildImageAsync(result),
                PreviewKind.Text or PreviewKind.Code or PreviewKind.Json => BuildText(result),
                PreviewKind.Hex => BuildHex(result),
                PreviewKind.Media => BuildMedia(result),
                PreviewKind.WebView => BuildWebView(result),
                PreviewKind.Document => BuildDocument(result),
                PreviewKind.Spreadsheet => BuildSpreadsheet(result),
                PreviewKind.Archive => BuildArchive(result),
                PreviewKind.Model3D => await BuildModel3DAsync(result),
                PreviewKind.Font => BuildFont(result),
                PreviewKind.Email => BuildEmail(result),
                PreviewKind.Database => BuildDatabase(result),
                PreviewKind.Subtitle => BuildSubtitle(result),
                PreviewKind.Placeholder => BuildPlaceholder(result),
                PreviewKind.Empty => BuildEmpty(),
                _ => null,
            };

            if (content is not null) HostRoot.Children.Add(content);
        }
        catch (Exception ex)
        {
            // A renderer must never leave the panel blank without a reason.
            HostRoot.Children.Add(BuildRenderError(result, ex));
        }
    }

    /// <summary>Visible failure state so a broken renderer is diagnosable.</summary>
    private static UIElement BuildRenderError(PreviewResult r, Exception ex)
    {
        var panel = new StackPanel { Spacing = 10, MaxWidth = 460 };
        panel.Children.Add(new TextBlock
        {
            Text = $"无法预览“{r.Title}”",
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = ex.Message,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = Brush("TextFillColorSecondaryBrush"),
        });

        return new Border
        {
            Background = Brush("CardBackgroundFillColorDefaultBrush"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = panel,
        };
    }

    // ── Image ───────────────────────────────────────────────────────
    private async Task<UIElement> BuildImageAsync(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 10 };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var zoomOut = MakeButton("\uE108", "缩小");
        var zoomIn = MakeButton("\uE109", "放大");
        var fit = MakeButton("\uE9A6", "适应窗口");
        var actual = MakeButton("\uE8A7", "原始大小");
        var rotate = MakeButton("\uE7AD", "旋转 90°");
        var bg = MakeButton("\uE790", "切换背景");
        toolbar.Children.Add(zoomOut); toolbar.Children.Add(zoomIn);
        toolbar.Children.Add(fit); toolbar.Children.Add(actual);
        toolbar.Children.Add(rotate); toolbar.Children.Add(bg);

        // A plain border reads better than a checkerboard at this scale.
        var border = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Background = Brush("CardBackgroundFillColorDefaultBrush"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 320,
            MaxHeight = 620,
        };
        var image = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        scroller.Content = image;
        border.Child = scroller;

        // Natural pixel size, filled in once the decoder reports it.
        double naturalW = 0, naturalH = 0, zoom = 1, rotation = 0;

        /// <summary>
        /// Recomputes the rendered box. zoom == 1 with fit mode means "let the
        /// panel decide"; explicit zoom sets a fixed box so scrolling works.
        /// </summary>
        void ApplySize()
        {
            if (naturalW <= 0 || naturalH <= 0) return;

            if (_imageFitMode)
            {
                // Uniform stretch + no fixed size: the panel constrains it and
                // the aspect ratio is preserved automatically.
                image.Width = double.NaN;
                image.Height = double.NaN;
                image.Stretch = Stretch.Uniform;
                return;
            }

            var flip = (int)(rotation / 90) % 2 == 1;
            image.Stretch = Stretch.Fill;
            image.Width = (flip ? naturalH : naturalW) * zoom;
            image.Height = (flip ? naturalW : naturalH) * zoom;
        }

        zoomIn.Click += (_, _) => { _imageFitMode = false; zoom = Math.Min(zoom * 1.25, 8); ApplySize(); };
        zoomOut.Click += (_, _) => { _imageFitMode = false; zoom = Math.Max(zoom / 1.25, 0.1); ApplySize(); };
        fit.Click += (_, _) => { _imageFitMode = true; FitToPanel(); };
        actual.Click += (_, _) => { _imageFitMode = false; zoom = 1; ApplySize(); };
        rotate.Click += (_, _) =>
        {
            rotation = (rotation + 90) % 360;
            image.RenderTransform = new RotateTransform { Angle = rotation, CenterX = 0.5, CenterY = 0.5 };
            ApplySize();
        };
        bg.Click += (_, _) =>
        {
            border.Background = border.Background is SolidColorBrush sb && sb.Color == Colors.White
                ? Brush("CardBackgroundFillColorDefaultBrush")
                : new SolidColorBrush(Colors.White);
        };

        root.Children.Add(toolbar);
        root.Children.Add(border);

        BitmapImage? decoded = null;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(r.ImagePath!);
            using var stream = await file.OpenAsync(FileAccessMode.Read);
            decoded = new BitmapImage();
            await decoded.SetSourceAsync(stream);
        }
        catch { decoded = null; }

        if (decoded is null)
        {
            decoded = await TryScaledDecodeAsync(r.ImagePath!);
        }

        if (decoded is null)
        {
            root.Children.Add(new TextBlock
            {
                Text = "此图像无法解码显示。",
                Foreground = Brush("TextFillColorSecondaryBrush"),
                FontSize = 12,
            });
            return root;
        }

        image.Source = decoded;
        naturalW = decoded.PixelWidth > 0 ? decoded.PixelWidth : decoded.DecodePixelWidth;
        naturalH = decoded.PixelHeight > 0 ? decoded.PixelHeight : 0;

        // Fit mode lets the panel constrain the picture (Uniform stretch, no
        // fixed size), so it adapts to any resize for free.
        void FitToPanel()
        {
            if (naturalW <= 0 || naturalH <= 0) return;
            _imageFitMode = true;
            zoom = 1;
            ApplySize();
        }

        // Start fitted, and stay fitted through window resizes and pane
        // toggles. Layout fires SizeChanged before we can measure, so both
        // Loaded and SizeChanged attempt a fit; FitToPanel is a no-op until
        // real dimensions are known.
        _imageFitMode = true;
        scroller.SizeChanged += (_, _) => { if (_imageFitMode) FitToPanel(); };
        scroller.Loaded += (_, _) => FitToPanel();
        root.SizeChanged += (_, _) => { if (_imageFitMode) FitToPanel(); };

        ApplySize();

        return root;
    }

    /// <summary>
    /// Decodes through BitmapDecoder with an explicit decode-pixel box, which
    /// succeeds for images the default BitmapImage path rejects (huge
    /// dimensions, unusual colour profiles, truncated tails).
    /// </summary>
    private static async Task<BitmapImage?> TryScaledDecodeAsync(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenAsync(FileAccessMode.Read);
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);

            // Ask BitmapImage for a bounded decode box; it honours the pixel
            // budget without us re-implementing the WIC transform chain.
            const uint maxEdge = 4096;
            uint w = decoder.PixelWidth, h = decoder.PixelHeight;
            double scale = Math.Min(1.0, Math.Min((double)maxEdge / Math.Max(1, w), (double)maxEdge / Math.Max(1, h)));

            using var seek = await file.OpenAsync(FileAccessMode.Read);
            var bitmap = new BitmapImage();
            if (scale < 1.0)
            {
                bitmap.DecodePixelWidth = Math.Max(1, (int)(w * scale));
            }
            await bitmap.SetSourceAsync(seek);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    // ── Text / hex ──────────────────────────────────────────────────
    private static UIElement BuildText(PreviewResult r)
    {
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        var tb = new TextBlock
        {
            Text = r.Text ?? "",
            FontFamily = Mono,
            FontSize = 12,
            IsTextSelectionEnabled = true,
            TextWrapping = r.Kind == PreviewKind.Text ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        scroll.Content = new Border { Child = tb, Padding = new Thickness(16), Background = Brush("CardBackgroundFillColorDefaultBrush"), CornerRadius = new CornerRadius(8) };
        return scroll;
    }

    private static UIElement BuildHex(PreviewResult r)
    {
        var panel = new StackPanel { Spacing = 0 };
        foreach (var line in r.HexLines ?? Array.Empty<HexLine>())
        {
            var g = new Grid { ColumnSpacing = 16 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            AddMono(g, line.Offset, 0, "TextFillColorTertiaryBrush");
            AddMono(g, line.Hex, 1, null);
            AddMono(g, line.Ascii, 2, null);
            panel.Children.Add(g);
        }
        return WrapCard(panel);
    }

    // ── Media ───────────────────────────────────────────────────────
    private UIElement BuildMedia(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 10 };

        var source = Windows.Media.Core.MediaSource.CreateFromUri(
            new Uri(r.MediaPath!, UriKind.Absolute));

        // The element owns the visual surface; the player owns decoding.
        // Only the element gets Source, otherwise the two disagree and the
        // video area stays black.
        _player = new Windows.Media.Playback.MediaPlayer
        {
            AutoPlay = false,
            Source = source,
        };

        _media = new MediaPlayerElement
        {
            AreTransportControlsEnabled = true,
            AutoPlay = false,
            Stretch = Stretch.Uniform,
            MinHeight = r.IsAudio ? 96 : 380,
            MaxHeight = r.IsAudio ? 150 : 640,
        };

        // Attaching the player after creation is what actually binds the
        // surface; assigning Source directly leaves the frame unrendered on
        // unpackaged apps.
        _media.SetMediaPlayer(_player);
        _media.TransportControls.IsCompact = r.IsAudio;

        // Render the first frame without waiting for a click, and surface a
        // readable message if the file cannot be decoded at all.
        var hint = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("TextFillColorTertiaryBrush"),
            Visibility = Visibility.Collapsed,
        };

        _player.MediaOpened += (_, _) =>
        {
            hint.Visibility = Visibility.Collapsed;
            _player.Play();
            _player.Pause();
            _player.PlaybackSession.Position = TimeSpan.Zero;
        };
        _player.MediaFailed += (_, e) =>
        {
            hint.Text = $"无法播放此文件：{e.ErrorMessage}";
            hint.Visibility = Visibility.Visible;
        };

        root.Children.Add(_media);
        root.Children.Add(hint);

        // Start playback once the element is in the tree so the frame shows.
        _media.Loaded += (_, _) =>
        {
            try { _player.Play(); } catch { }
        };

        return root;
    }

    // ── WebView2 (PDF / sanitised HTML) ─────────────────────────────
    private UIElement BuildWebView(PreviewResult r)
    {
        var root = new Grid { MinHeight = 480 };
        var note = new TextBlock
        {
            Text = r.WebViewHtml is null ? "正在打开 PDF…" : "HTML 已隔离脚本、表单与远程资源",
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 6),
            Foreground = Brush("TextFillColorTertiaryBrush"),
        };
        var grid = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(note, 0); Grid.SetRow(grid, 1);
        root.Children.Add(note); root.Children.Add(grid);

        _webView = new WebView2 { MinHeight = 440 };
        grid.Children.Add(_webView);

        var fallback = new TextBlock
        {
            Text = "本机没有安装 WebView2 运行时，无法显示这一页。\n" +
                   "安装 Microsoft Edge WebView2 Runtime 后重新打开即可。",
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            FontSize = 13,
            Foreground = Brush("TextFillColorSecondaryBrush"),
            Visibility = Visibility.Collapsed,
        };
        grid.Children.Add(fallback);

        _ = InitWebViewAsync(_webView, fallback, r);
        return root;
    }

    private static async Task InitWebViewAsync(WebView2 view, TextBlock fallback, PreviewResult r)
    {
        try
        {
            await view.EnsureCoreWebView2Async();
            view.CoreWebView2.Settings.AreDevToolsEnabled = false;
            view.CoreWebView2.Settings.IsScriptEnabled = r.WebViewHtml is null;
            if (r.WebViewHtml is not null)
                view.NavigateToString(r.WebViewHtml);
            else
                view.CoreWebView2.Navigate(new Uri(r.MediaPath!, UriKind.Absolute).AbsoluteUri);
        }
        catch
        {
            // No WebView2 runtime on this machine (common on a fresh ARM64
            // device): say so instead of leaving an empty pane.
            view.Visibility = Visibility.Collapsed;
            fallback.Visibility = Visibility.Visible;
        }
    }

    // ── Documents / email / info ────────────────────────────────────
    private static UIElement BuildDocument(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 8 };
        if (r.InfoRows is { Count: > 0 }) root.Children.Add(BuildInfoGrid(r.InfoRows));
        foreach (var b in r.DocBlocks ?? Array.Empty<DocBlock>())
        {
            root.Children.Add(new TextBlock
            {
                Text = b.Text,
                FontSize = b.Style == "Heading" ? 16 : 13,
                FontWeight = b.Style == "Heading" ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, b.Style == "Heading" ? 12 : 2, 0, 2),
                Foreground = b.Style == "Heading" ? Brush("AccentFillColorDefaultBrush") : Brush("TextFillColorPrimaryBrush"),
                IsTextSelectionEnabled = true,
            });
        }
        return WrapCard(root);
    }

    private static UIElement BuildEmail(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 10 };
        if (r.InfoRows is not null) root.Children.Add(BuildInfoGrid(r.InfoRows));
        root.Children.Add(new TextBlock { Text = "正文", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        root.Children.Add(new TextBlock { Text = r.Text ?? "", TextWrapping = TextWrapping.Wrap, FontSize = 12, IsTextSelectionEnabled = true });
        return WrapCard(root);
    }

    // ── 3D viewport (WebGL through WebView2) ──────────────────────
    private async Task<UIElement> BuildModel3DAsync(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 10 };

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var wire = MakeButton("\uE809", "线框模式");
        var reset = MakeButton("\uE72C", "重置视角");
        toolbar.Children.Add(wire);
        toolbar.Children.Add(reset);

        var viewport = new WebView2
        {
            MinHeight = 460,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var frame = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Brush("ControlFillColorSecondaryBrush"),
            Child = viewport,
            MinHeight = 460,
        };

        root.Children.Add(toolbar);
        root.Children.Add(frame);

        if (r.InfoRows is { Count: > 0 })
        {
            var info = new Border
            {
                Background = Brush("CardBackgroundFillColorDefaultBrush"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Child = BuildInfoGrid(r.InfoRows),
            };
            root.Children.Add(info);
        }

        try
        {
            await viewport.EnsureCoreWebView2Async();
            var core = viewport.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;

            var html = LoadViewerHtml();
            var tcs = new TaskCompletionSource<bool>();
            void OnNav(object? s, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
            {
                core.NavigationCompleted -= OnNav;
                tcs.TrySetResult(e.IsSuccess);
            }
            core.NavigationCompleted += OnNav;
            core.NavigateToString(html);

            if (!await tcs.Task) return root;

            if (r.Mesh is not null)
                await PushMeshAsync(core, r.Mesh);

            wire.Click += async (_, _) =>
            {
                try { await core.ExecuteScriptAsync("window.toggleWireframe && window.toggleWireframe()"); }
                catch { }
            };
            reset.Click += async (_, _) =>
            {
                try { await core.ExecuteScriptAsync("window.resetView && window.resetView()"); }
                catch { }
            };
        }
        catch
        {
            frame.Child = new TextBlock
            {
                Text = "三维视口未能初始化。",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16),
                Foreground = Brush("TextFillColorSecondaryBrush"),
            };
        }

        return root;
    }

    private static string LoadViewerHtml()
    {
        // The viewer ships as Content next to the exe; fall back to an inline
        // message if it is missing so the panel never renders blank.
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "viewer3d.html");
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        catch { }

        return "<html><body style=\"font:12px 'Segoe UI';color:#ccc;padding:20px\">" +
               "三维查看器资源缺失，请重新构建项目。</body></html>";
    }

    /// <summary>
    /// Sends the mesh to the WebGL page. Chunked base64 keeps the string small
    /// enough for ExecuteScriptAsync to handle large models reliably.
    /// </summary>
    private static async Task PushMeshAsync(Microsoft.Web.WebView2.Core.CoreWebView2 core, Mesh3D mesh)
    {
        var posBytes = new byte[mesh.Positions.Length * 4];
        Buffer.BlockCopy(mesh.Positions, 0, posBytes, 0, posBytes.Length);
        var nrmBytes = new byte[mesh.Normals.Length * 4];
        Buffer.BlockCopy(mesh.Normals, 0, nrmBytes, 0, nrmBytes.Length);
        var idxBytes = new byte[mesh.Indices.Length * 4];
        Buffer.BlockCopy(mesh.Indices, 0, idxBytes, 0, idxBytes.Length);

        var paths = mesh.Paths.Select(p =>
        {
            var bytes = new byte[p.Length * 4];
            Buffer.BlockCopy(p, 0, bytes, 0, bytes.Length);
            return Convert.ToBase64String(bytes);
        }).ToList();

        var stats = mesh.Paths.Count > 0
            ? $"{mesh.Paths.Sum(p => p.Length / 3):N0} 路径点"
            : $"{mesh.Positions.Length / 3:N0} 顶点 · {mesh.TriangleCount:N0} 三角形";

        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            positions = Convert.ToBase64String(posBytes),
            normals = Convert.ToBase64String(nrmBytes),
            indices = Convert.ToBase64String(idxBytes),
            paths,
            min = new[] { mesh.MinX, mesh.MinY, mesh.MinZ },
            max = new[] { mesh.MaxX, mesh.MaxY, mesh.MaxZ },
            stats,
        });

        await core.ExecuteScriptAsync(
            "window.loadMesh && window.loadMesh(" + DecodeScript + "(" + System.Text.Json.JsonSerializer.Serialize(payload) + "))");
    }

    /// <summary>Decodes the base64 payload inside the page into typed arrays.</summary>
    private const string DecodeScript = @"(function(payloadJson){
        var d = JSON.parse(payloadJson);
        function toF32(b64){
            var bin = atob(b64), n = bin.length, bytes = new Uint8Array(n);
            for (var i = 0; i < n; i++) bytes[i] = bin.charCodeAt(i);
            return new Float32Array(bytes.buffer);
        }
        function toU32(b64){
            var bin = atob(b64), n = bin.length, bytes = new Uint8Array(n);
            for (var i = 0; i < n; i++) bytes[i] = bin.charCodeAt(i);
            return new Uint32Array(bytes.buffer);
        }
        return {
            positions: Array.from(toF32(d.positions)),
            normals: Array.from(toF32(d.normals)),
            indices: Array.from(toU32(d.indices)),
            paths: d.paths.map(function(x){ return Array.from(toF32(x)); }),
            min: d.min, max: d.max, stats: d.stats
        };
    })";

    private static UIElement BuildInfoGrid(IEnumerable<InfoRow> rows)
    {
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int i = 0;
        foreach (var row in rows)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = row.Label, FontSize = 11, Foreground = Brush("TextFillColorTertiaryBrush") };
            var v = new TextBlock { Text = row.Value, FontSize = 11, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Grid.SetRow(k, i); Grid.SetColumn(k, 0);
            Grid.SetRow(v, i); Grid.SetColumn(v, 1);
            grid.Children.Add(k); grid.Children.Add(v);
            i++;
        }
        return grid;
    }

    // ── Spreadsheet / database / archive / subtitle ─────────────────
    private static UIElement BuildSpreadsheet(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 10 };
        foreach (var sheet in r.Sheets ?? Array.Empty<SheetData>())
        {
            root.Children.Add(new TextBlock { Text = $"工作表：{sheet.Name}" + (sheet.Truncated ? $"（仅显示前 300 行，共 {sheet.TotalRows} 行）" : ""), FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            root.Children.Add(BuildTable(sheet.Headers, sheet.Rows));
        }
        return WrapCard(root);
    }

    private static UIElement BuildDatabase(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 12 };
        foreach (var t in r.DbTables ?? Array.Empty<DbTableData>())
        {
            root.Children.Add(new TextBlock { Text = $"表：{t.Name}" + (t.Truncated ? "（前 250 行）" : ""), FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            root.Children.Add(BuildTable(t.Columns, t.Rows));
        }
        return WrapCard(root);
    }

    private static UIElement BuildTable(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 460 };
        var grid = new Grid { Padding = new Thickness(1), Background = Brush("DividerStrokeColorDefaultBrush") };
        int cols = Math.Max(headers.Count, rows.FirstOrDefault()?.Count ?? 0);
        cols = Math.Min(cols, 40);
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });

        void AddCell(string text, int row, int col, bool head)
        {
            var b = new Border
            {
                Background = head ? Brush("ControlFillColorSecondaryBrush") : Brush("CardBackgroundFillColorDefaultBrush"),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0.5),
            };
            b.Child = new TextBlock { Text = text, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Mono, IsTextSelectionEnabled = true };
            Grid.SetRow(b, row); Grid.SetColumn(b, col);
            grid.Children.Add(b);
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < cols; c++) AddCell(c < headers.Count ? headers[c] : $"列{c + 1}", 0, c, true);
        for (int ri = 0; ri < rows.Count; ri++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cols; c++) AddCell(c < rows[ri].Count ? rows[ri][c] : "", ri + 1, c, false);
        }
        scroll.Content = grid;
        return scroll;
    }

    private static UIElement BuildArchive(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 4 };
        root.Children.Add(new TextBlock { Text = "包内条目（上限 800）", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var e in r.ArchiveEntries ?? Array.Empty<ArchiveEntry>())
        {
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            var icon = new FontIcon { Glyph = e.IsDirectory ? "\uE8B7" : "\uE7C3", FontSize = 12, Foreground = Brush("TextFillColorSecondaryBrush") };
            var name = new TextBlock { Text = e.Path, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true };
            var size = new TextBlock { Text = e.IsDirectory ? "文件夹" : FileItem.FormatSize(e.Size), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, Foreground = Brush("TextFillColorTertiaryBrush") };
            Grid.SetColumn(icon, 0); Grid.SetColumn(name, 1); Grid.SetColumn(size, 2);
            g.Children.Add(icon); g.Children.Add(name); g.Children.Add(size);
            root.Children.Add(g);
        }
        return WrapCard(root);
    }

    private static UIElement BuildSubtitle(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 6 };
        foreach (var c in r.SubtitleCues ?? Array.Empty<SubtitleCue>())
        {
            var card = new Border { Background = Brush("ControlFillColorSecondaryBrush"), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6) };
            var sp = new StackPanel { Spacing = 3 };
            sp.Children.Add(new TextBlock { Text = $"#{c.Index}  {c.Time}", FontSize = 10, FontFamily = Mono, Foreground = Brush("TextFillColorTertiaryBrush") });
            sp.Children.Add(new TextBlock { Text = c.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            card.Child = sp;
            root.Children.Add(card);
        }
        return WrapCard(root);
    }

    private static UIElement BuildFont(PreviewResult r)
    {
        var root = new StackPanel { Spacing = 14 };
        if (r.InfoRows is not null) root.Children.Add(BuildInfoGrid(r.InfoRows));
        var slider = new Slider { Minimum = 14, Maximum = 72, Value = 28, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        var sample = new TextBlock { Text = r.FontSample ?? "", FontSize = 28, TextWrapping = TextWrapping.Wrap };
        slider.ValueChanged += (_, e) => sample.FontSize = e.NewValue;
        root.Children.Add(new TextBlock { Text = "字号", FontSize = 11, Foreground = Brush("TextFillColorTertiaryBrush") });
        root.Children.Add(slider);
        root.Children.Add(sample);
        root.Children.Add(new TextBlock { Text = "注：字形样张使用系统默认字体渲染（WinUI 不支持从任意文件路径加载字体文件）。", FontSize = 10, TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextFillColorTertiaryBrush") });
        return WrapCard(root);
    }

    private static UIElement BuildEmpty()
    {
        var sp = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 14,
            Margin = new Thickness(0, 40, 0, 24),
            MaxWidth = 340,
        };

        var badge = new Border
        {
            Width = 68, Height = 68,
            CornerRadius = new CornerRadius(20),
            Background = Brush("SubtleFillColorSecondaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        badge.Child = new FontIcon
        {
            Glyph = "\uE7C3",
            FontSize = 30,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brush("TextFillColorSecondaryBrush"),
        };
        sp.Children.Add(badge);

        var heading = new TextBlock
        {
            Text = "选择一个文件开始预览",
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        sp.Children.Add(heading);

        var hint = new TextBlock
        {
            Text = "图片 · 音视频 · Office · PDF · 压缩包 · 3D · 字体 · 数据库 · 代码",
            FontSize = 11,
            LineHeight = 18,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Foreground = Brush("TextFillColorTertiaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        sp.Children.Add(hint);

        return sp;
    }

    private static UIElement BuildPlaceholder(PreviewResult r)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 12, Margin = new Thickness(0, 40, 0, 0) };
        var b = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(18), Background = Brush("ControlFillColorSecondaryBrush") };
        b.Child = new FontIcon { Glyph = r.Glyph ?? "\uE7C3", FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("TextFillColorSecondaryBrush") };
        sp.Children.Add(b);
        sp.Children.Add(new TextBlock { Text = r.Message ?? "", FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, Foreground = Brush("TextFillColorSecondaryBrush") });
        return sp;
    }

    // ── Helpers ─────────────────────────────────────────────────────
    private static UIElement WrapCard(UIElement inner) => new Border
    {
        Background = Brush("CardBackgroundFillColorDefaultBrush"),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16),
        Child = inner,
    };

    private static void AddMono(Grid grid, string text, int col, string? resource)
    {
        var t = new TextBlock { Text = text, FontFamily = Mono, FontSize = 11 };
        if (resource is not null) t.Foreground = Brush(resource);
        Grid.SetColumn(t, col);
        grid.Children.Add(t);
    }

    private static Brush Brush(string key) =>
        Application.Current.Resources.TryGetValue(key, out var o) && o is Brush b
            ? b : new SolidColorBrush(Colors.Gray);

    private static Button MakeButton(string glyph, string tip)
    {
        var b = new Button { Width = 32, Height = 30, Padding = new Thickness(0) };
        b.Content = new FontIcon { Glyph = glyph, FontSize = 13 };
        ToolTipService.SetToolTip(b, tip);
        return b;
    }

    private void ReleaseMedia()
    {
        if (_media is not null) _media.Source = null;
        _media = null;
        if (_player is not null)
        {
            try { _player.Pause(); _player.Source = null; _player.Dispose(); } catch { }
            _player = null;
        }
    }

    /// <summary>
    /// Tears down everything that holds a native resource (MediaPlayer,
    /// WebView2). Called when the owning tab is closed so closed tabs do not
    /// keep decoders or browser processes alive.
    /// </summary>
    public void ReleaseAll()
    {
        ReleaseMedia();

        if (_webView is not null)
        {
            try { _webView.Close(); } catch { }
            _webView = null;
        }

        // Walk the tree: the 3D viewport creates its own WebView2 that is not
        // tracked in a field.
        foreach (var view in Descendants(HostRoot).OfType<WebView2>().ToList())
        {
            try { view.Close(); } catch { }
            try { view.CoreWebView2?.Stop(); } catch { }
        }

        HostRoot.Children.Clear();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
