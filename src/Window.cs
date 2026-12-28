using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DibalApp
{
    // The program's own window. It lives as long as the program does, so a page can never outlive the part that serves it.
    static class MainWindow
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        // False means this computer has no WebView2 runtime (old Windows): the caller opens Edge or Chrome instead.
        public static bool Run(string url, string dir, Func<bool> busy)
        {
            try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); } catch { }
            try { SetCurrentProcessExplicitAppUserModelID("AurexScale.App"); } catch { }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try { if (!Ready()) return false; return Show(url, dir, busy); }
            catch (FileNotFoundException) { return false; }
            catch (DllNotFoundException) { return false; }
            catch (BadImageFormatException) { return false; }
        }
        static bool Ready() { try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); } catch (WebView2RuntimeNotFoundException) { return false; } }
        static bool Show(string url, string dir, Func<bool> busy) { using (Main f = new Main(url, dir, busy)) { Application.Run(f); return !f.Failed; } }

        sealed class Main : Form
        {
            public bool Failed;
            readonly WebView2 web = new WebView2(); readonly Label wait = new Label(); readonly string url, dir;
            readonly EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "AurexScaleShow"); readonly RegisteredWaitHandle reg;

            public Main(string u, string d, Func<bool> busy)
            {
                url = u; dir = d; Text = "AUREX SCALE"; BackColor = Color.FromArgb(15, 50, 46);
                try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
                AutoScaleMode = AutoScaleMode.Dpi; Rectangle a = Screen.PrimaryScreen.WorkingArea;
                MinimumSize = new Size(Math.Min(900, a.Width), Math.Min(600, a.Height)); Size = new Size(Math.Min(1380, a.Width), Math.Min(860, a.Height));
                StartPosition = FormStartPosition.CenterScreen; WindowState = FormWindowState.Maximized;
                wait.Dock = DockStyle.Fill; wait.TextAlign = ContentAlignment.MiddleCenter; wait.ForeColor = Color.White; wait.Font = new Font("Segoe UI", 20f); wait.Text = "AUREX SCALE"; Controls.Add(wait);
                web.Dock = DockStyle.Fill; web.Visible = false; web.DefaultBackgroundColor = BackColor; Controls.Add(web);
                IntPtr h = Handle;
                reg = ThreadPool.RegisterWaitForSingleObject(show, delegate { try { BeginInvoke((Action)Raise); } catch { } }, null, -1, false);
                Load += delegate { Start(); };
                FormClosing += delegate(object s, FormClosingEventArgs e)
                {
                    if (busy() && e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this, "في ترحيل أو استقبال شغال هلأ. إذا سكّرت، بيوقف بالنص.\nبدك تسكّر؟", "AUREX SCALE", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) != DialogResult.Yes) e.Cancel = true;
                };
                FormClosed += delegate { reg.Unregister(null); };
            }
            void Raise() { if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Maximized; Activate(); TopMost = true; TopMost = false; }

            async void Start()
            {
                try
                {
                    CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(dir, "window"), new CoreWebView2EnvironmentOptions(null, "ar"));
                    await web.EnsureCoreWebView2Async(env);
                    CoreWebView2Settings o = web.CoreWebView2.Settings;
                    o.AreDevToolsEnabled = false; o.AreDefaultContextMenusEnabled = false; o.IsStatusBarEnabled = false; o.IsZoomControlEnabled = false; o.AreBrowserAcceleratorKeysEnabled = false; o.IsPasswordAutosaveEnabled = false; o.IsGeneralAutofillEnabled = false;
                    web.CoreWebView2.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; Uri x; if (Uri.TryCreate(e.Uri, UriKind.Absolute, out x) && (x.Scheme == "http" || x.Scheme == "https")) try { Process.Start(new ProcessStartInfo(x.AbsoluteUri) { UseShellExecute = true }); } catch { } };
                    web.CoreWebView2.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs e)
                    {
                        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) BeginInvoke((Action)delegate { try { web.Reload(); } catch { } });
                        else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) BeginInvoke((Action)delegate { MessageBox.Show(this, "نافذة البرنامج وقفت. سكّر البرنامج وافتحه من جديد. بياناتك محفوظة.", "AUREX SCALE"); Close(); });
                    };
                    web.NavigationCompleted += delegate { if (!web.Visible) { web.Visible = true; wait.Visible = false; web.Focus(); } };
                    web.Source = new Uri(url);
                }
                catch (Exception e) { Failed = true; try { File.AppendAllText(Path.Combine(dir, "log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " window: " + e.Message + "\r\n"); } catch { } Close(); }
            }
        }
    }
}
