using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("FileLens 万览")]
[assembly: AssemblyDescription("本地运行的全格式文件预览器")]
[assembly: AssemblyProduct("FileLens 万览")]
[assembly: AssemblyCompany("FileLens")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace FileLensLauncher
{
    internal static class Program
    {
        private static Process ServerProcess;
        private static string PortFile;
        private static string BaseDir;
        private static string SelectedFile;
        private static bool Stopping;

        [STAThread]
        private static void Main(string[] args)
        {
            BaseDir = AppDomain.CurrentDomain.BaseDirectory;
            SelectedFile = args.Length > 0 ? args[0] : null;
            string serverExe = Path.Combine(BaseDir, "FileLensServer.exe");
            if (!File.Exists(serverExe))
            {
                ShowError("未找到 FileLensServer.exe。请完整解压 FileLens 文件夹，不要只复制 FileLens.exe。");
                return;
            }

            PortFile = Path.Combine(BaseDir, ".cache", "launcher-port.txt");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PortFile));
                if (File.Exists(PortFile))
                    File.Delete(PortFile);
            }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var form = new Form
            {
                Text = "FileLens 万览",
                StartPosition = FormStartPosition.CenterScreen,
                WindowState = FormWindowState.Maximized,
                MinimumSize = new Size(900, 600),
                BackColor = Color.FromArgb(11, 13, 11),
            };
            try
            {
                form.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            var loading = new Label
            {
                Dock = DockStyle.Fill,
                Text = "FileLens 万览\n\n正在启动本地预览服务…",
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(215, 255, 99),
                BackColor = Color.FromArgb(11, 13, 11),
                Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Regular),
            };
            form.Controls.Add(loading);

            form.FormClosed += delegate { StopServer(); };
            form.Shown += async delegate
            {
                await StartPreviewAsync(form, loading, serverExe);
            };

            Application.Run(form);
            StopServer();
        }

        private static async Task StartPreviewAsync(Form form, Label loading, string serverExe)
        {
            try
            {
                ServerProcess = Process.Start(BuildStartInfo(serverExe));
                if (ServerProcess == null)
                    throw new Exception("服务进程启动失败。");

                int port = await Task.Run(delegate { return WaitForPort(25000); });
                if (Stopping || form.IsDisposed)
                    return;
                if (port <= 0)
                    throw new Exception("本地服务启动超时。请检查杀毒软件是否拦截 FileLensServer.exe。");

                string url = "http://127.0.0.1:" + port + "/";
                bool ready = await Task.Run(delegate { return WaitForPing(url + "api/ping", 15000); });
                if (Stopping || form.IsDisposed)
                    return;
                if (!ready)
                    throw new Exception("本地服务没有正常响应。请查看 .cache\\filelens.log。");

                var web = new WebView2 { Dock = DockStyle.Fill };
                try
                {
                    web.CreationProperties = new CoreWebView2CreationProperties
                    {
                        UserDataFolder = Path.Combine(BaseDir, ".cache", "webview")
                    };
                }
                catch { }
                form.Controls.Add(web);
                web.BringToFront();
                await web.EnsureCoreWebView2Async(null);
                if (Stopping || form.IsDisposed)
                    return;

                web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                form.Controls.Remove(loading);
                loading.Dispose();
                web.CoreWebView2.Navigate(url);
            }
            catch (Exception ex)
            {
                StopServer();
                if (!Stopping && !form.IsDisposed)
                {
                    ShowError("无法启动 FileLens 内置预览：\n" + ex.Message +
                              "\n\n请安装 Microsoft Edge WebView2 Runtime 后重试，或查看 .cache\\filelens.log。");
                    form.Close();
                }
            }
        }

        private static ProcessStartInfo BuildStartInfo(string serverExe)
        {
            var parts = new List<string> { "--headless", "--port", "0", "--port-file", Quote(PortFile) };
            if (!String.IsNullOrWhiteSpace(SelectedFile))
            {
                parts.Add("--path");
                parts.Add(Quote(SelectedFile));
            }

            return new ProcessStartInfo
            {
                FileName = serverExe,
                Arguments = String.Join(" ", parts.ToArray()),
                WorkingDirectory = BaseDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static int WaitForPort(int timeoutMs)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    if (File.Exists(PortFile))
                    {
                        int port;
                        if (Int32.TryParse(File.ReadAllText(PortFile).Trim(), out port) && port > 0 && port < 65536)
                            return port;
                    }
                }
                catch { }
                if (ServerProcess != null && ServerProcess.HasExited)
                    return -1;
                Thread.Sleep(120);
            }
            return -1;
        }

        private static bool WaitForPing(string url, int timeoutMs)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(url);
                    request.Proxy = null;
                    request.Timeout = 800;
                    request.ReadWriteTimeout = 800;
                    using (var response = (HttpWebResponse)request.GetResponse())
                    {
                        if (response.StatusCode == HttpStatusCode.OK)
                            return true;
                    }
                }
                catch { }
                Thread.Sleep(120);
            }
            return false;
        }

        private static void StopServer()
        {
            if (Stopping)
                return;
            Stopping = true;
            try
            {
                if (ServerProcess != null && !ServerProcess.HasExited)
                {
                    ServerProcess.Kill();
                    ServerProcess.WaitForExit(2000);
                }
            }
            catch { }
            try
            {
                if (!String.IsNullOrEmpty(PortFile) && File.Exists(PortFile))
                    File.Delete(PortFile);
            }
            catch { }
        }

        private static void ShowError(string message)
        {
            MessageBox.Show(message, "FileLens 万览", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
