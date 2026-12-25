using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using System.Threading;
using System.Runtime.InteropServices;

namespace PCLUnlockTool
{
    internal static class NativeDrop
    {
        [DllImport("shell32.dll")]
        internal static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder lpszFile, uint cch);
        [DllImport("shell32.dll")]
        internal static extern void DragFinish(IntPtr hDrop);
        [DllImport("shell32.dll")]
        internal static extern bool IsUserAnAdmin();
        [DllImport("user32.dll")]
        internal static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint message, uint action, IntPtr pChangeFilterStruct);

        internal const uint WM_DROPFILES = 0x0233;
        internal const uint WM_COPYDATA = 0x004A;
        internal const uint WM_COPYGLOBALDATA = 0x0049;
        internal const uint MSGFLT_ALLOW = 1;

        // 管理员（高完整性）进程默认收不到普通权限资源管理器的拖放，UIPI 会拦截
        // WM_DROPFILES / WM_COPYGLOBALDATA；这里对这些消息放行并登记 WM_DROPFILES 拖放目标。
        internal static void Enable(Control root)
        {
            Apply(root.Handle);
            foreach (Control c in root.Controls) Enable(c);
        }

        private static void Apply(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            ChangeWindowMessageFilterEx(h, WM_DROPFILES, MSGFLT_ALLOW, IntPtr.Zero);
            ChangeWindowMessageFilterEx(h, WM_COPYDATA, MSGFLT_ALLOW, IntPtr.Zero);
            ChangeWindowMessageFilterEx(h, WM_COPYGLOBALDATA, MSGFLT_ALLOW, IntPtr.Zero);
            DragAcceptFiles(h, true);
        }
    }

    public class DropMessageFilter : IMessageFilter
    {
        private readonly MainForm form;
        public DropMessageFilter(MainForm f) { form = f; }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == (int)NativeDrop.WM_DROPFILES)
            {
                try
                {
                    StringBuilder sb = new StringBuilder(1024);
                    uint n = NativeDrop.DragQueryFile(m.WParam, 0, sb, (uint)sb.Capacity);
                    if (n > 0) form.SetPath(sb.ToString());
                }
                finally { NativeDrop.DragFinish(m.WParam); }
                return true;
            }
            return false;
        }
    }
    public static class Installer
    {
        public static string ResolveExe(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            string p = input.Trim().Trim('"');
            try
            {
                if (File.Exists(p)) return Path.GetFullPath(p);
                if (!Directory.Exists(p)) return null;

                string[] names = new string[] { "Plain Craft Launcher 2.exe", "Plain Craft Launcher.exe" };
                for (int i = 0; i < names.Length; i++)
                {
                    string c = Path.Combine(p, names[i]);
                    if (File.Exists(c)) return Path.GetFullPath(c);
                }

                string best = null;
                long bestLen = -1;
                string[] files = Directory.GetFiles(p, "*.exe");
                for (int i = 0; i < files.Length; i++)
                {
                    if (Path.GetFileName(files[i]).IndexOf("Plain Craft Launcher", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    long len = new FileInfo(files[i]).Length;
                    if (len > bestLen) { bestLen = len; best = files[i]; }
                }
                return best == null ? null : Path.GetFullPath(best);
            }
            catch { return null; }
        }

        public static string RunningPcl()
        {
            try
            {
                Process[] ps = Process.GetProcesses();
                List<string> names = new List<string>();
                for (int i = 0; i < ps.Length; i++)
                {
                    try
                    {
                        string n = ps[i].ProcessName;
                        if (n.IndexOf("Plain Craft Launcher", StringComparison.OrdinalIgnoreCase) >= 0) names.Add(n + " (PID " + ps[i].Id + ")");
                    }
                    catch { }
                }
                return string.Join("、", names.ToArray());
            }
            catch { return ""; }
        }

        private static string Explain(Exception ex)
        {
            if (ex is UnauthorizedAccessException)
                return ex.Message + "\n   → 目标文件正被占用或当前用户没有写权限：请先完全关闭 PCL2，再以管理员身份运行本工具重试。";
            return ex.Message;
        }

        private static bool TryWriteFile(string path, byte[] bytes, StringBuilder log, int attempts)
        {
            Exception last = null;
            for (int i = 0; i < attempts; i++)
            {
                try { File.WriteAllBytes(path, bytes); return true; }
                catch (IOException e) { last = e; Thread.Sleep(400); }
                catch (UnauthorizedAccessException e) { last = e; Thread.Sleep(400); }
            }
            Log(log, "[X] 写入失败：" + path + "\n   " + (last == null ? "" : Explain(last)));
            return false;
        }

        private static void Log(StringBuilder log, string s)
        {
            if (log != null) log.AppendLine(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
        }

        private static XmlElement GetOrCreate(XmlDocument doc, XmlElement parent, string name)
        {
            XmlElement n = parent.SelectSingleNode(name) as XmlElement;
            if (n == null)
            {
                n = doc.CreateElement(name);
                parent.AppendChild(n);
            }
            return n;
        }

        private static byte[] ReadEmbeddedDll()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("PCLUnlock.dll"))
            {
                if (s == null) throw new InvalidOperationException("EXE 中缺少内嵌的 PCLUnlock.dll 资源");
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        public static bool Install(string input, StringBuilder log)
        {
            try
            {
                string exePath = ResolveExe(input);
                if (exePath == null)
                {
                    Log(log, "[X] 找不到 PCL2 主程序。请选择包含 Plain Craft Launcher 2.exe 的文件夹。");
                    return false;
                }
                string dir = Path.GetDirectoryName(exePath);
                string dllPath = Path.Combine(dir, "PCLUnlock.dll");
                string cfgPath = exePath + ".config";
                string bakPath = cfgPath + ".pclunlock.bak";

                Log(log, "PCL2 主程序：" + exePath);

                string running = RunningPcl();
                if (running.Length > 0)
                    Log(log, "！检测到 PCL2 正在运行：" + running + "（若文件被占用，请先关闭它）");

                byte[] dllBytes = ReadEmbeddedDll();
                if (!TryWriteFile(dllPath, dllBytes, log, 5)) return false;
                Log(log, "已释放 PCLUnlock.dll（" + dllBytes.Length + " 字节）");

                XmlDocument doc;
                if (File.Exists(cfgPath))
                {
                    string oldCfg = File.ReadAllText(cfgPath);
                    if (oldCfg.IndexOf("PCLUnlock", StringComparison.Ordinal) < 0 && !File.Exists(bakPath))
                    {
                        File.Copy(cfgPath, bakPath, true);
                        Log(log, "已备份原有配置：" + bakPath);
                    }
                    doc = new XmlDocument();
                    doc.Load(cfgPath);
                }
                else
                {
                    doc = new XmlDocument();
                }

                XmlElement root = doc.DocumentElement;
                if (root == null || root.Name != "configuration")
                {
                    XmlDeclaration decl = doc.CreateXmlDeclaration("1.0", "utf-8", null);
                    doc.AppendChild(decl);
                    root = doc.CreateElement("configuration");
                    doc.AppendChild(root);
                }

                XmlElement startup = GetOrCreate(doc, root, "startup");
                if (startup.SelectSingleNode("supportedRuntime") == null)
                {
                    XmlElement sr = doc.CreateElement("supportedRuntime");
                    sr.SetAttribute("version", "v4.0");
                    sr.SetAttribute("sku", ".NETFramework,Version=v4.8");
                    startup.AppendChild(sr);
                }

                XmlElement runtime = GetOrCreate(doc, root, "runtime");

                XmlElement sw = runtime.SelectSingleNode("AppContextSwitchOverrides") as XmlElement;
                string existingVal = sw == null ? "" : sw.GetAttribute("value");
                if (sw == null)
                {
                    sw = doc.CreateElement("AppContextSwitchOverrides");
                    runtime.AppendChild(sw);
                }
                List<string> parts = new List<string>();
                if (!string.IsNullOrEmpty(existingVal))
                {
                    string[] ps = existingVal.Split(';');
                    for (int i = 0; i < ps.Length; i++) if (ps[i].Length > 0 && !parts.Contains(ps[i])) parts.Add(ps[i]);
                }
                string[] need = new string[] { "Switch.System.IO.UseLegacyPathHandling=false", "Switch.System.IO.BlockLongPaths=false" };
                for (int i = 0; i < need.Length; i++) if (!parts.Contains(need[i])) parts.Add(need[i]);
                sw.SetAttribute("value", string.Join(";", parts.ToArray()));

                XmlElement admAsm = GetOrCreate(doc, runtime, "appDomainManagerAssembly");
                admAsm.SetAttribute("value", "PCLUnlock, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null");
                XmlElement admType = GetOrCreate(doc, runtime, "appDomainManagerType");
                admType.SetAttribute("value", "PCLUnlock.PluginDomainManager");

                XmlWriterSettings ws = new XmlWriterSettings();
                ws.Indent = true;
                ws.Encoding = new UTF8Encoding(false);
                using (MemoryStream ms = new MemoryStream())
                {
                    using (XmlWriter wr = XmlWriter.Create(ms, ws))
                    {
                        doc.Save(wr);
                    }
                    if (!TryWriteFile(cfgPath, ms.ToArray(), log, 5)) return false;
                }
                Log(log, "已写入配置：" + cfgPath);
                Log(log, "[OK] 安装完成，直接启动 PCL2 即可。");
                return true;
            }
            catch (Exception ex)
            {
                Log(log, "[X] 安装失败：" + Explain(ex));
                return false;
            }
        }

        private static bool TryDelete(string path, StringBuilder log)
        {
            Exception last = null;
            for (int i = 0; i < 5; i++)
            {
                try { File.Delete(path); return true; }
                catch (IOException e) { last = e; Thread.Sleep(400); }
                catch (UnauthorizedAccessException e) { last = e; Thread.Sleep(400); }
            }
            Log(log, "[X] 删除失败：" + path + "\n   " + (last == null ? "" : Explain(last)));
            return false;
        }

        public static bool Uninstall(string input, StringBuilder log)
        {
            try
            {
                string exePath = ResolveExe(input);
                if (exePath == null)
                {
                    Log(log, "[X] 找不到 PCL2 主程序。请选择包含 Plain Craft Launcher 2.exe 的文件夹。");
                    return false;
                }
                string dir = Path.GetDirectoryName(exePath);
                string dllPath = Path.Combine(dir, "PCLUnlock.dll");
                string cfgPath = exePath + ".config";
                string bakPath = cfgPath + ".pclunlock.bak";

                Log(log, "PCL2 主程序：" + exePath);

                string running = RunningPcl();
                if (running.Length > 0)
                    Log(log, "！检测到 PCL2 正在运行：" + running + "（若文件被占用，请先关闭它）");

                if (File.Exists(bakPath))
                {
                    TryWriteFile(cfgPath, File.ReadAllBytes(bakPath), log, 5);
                    try { File.Delete(bakPath); } catch { }
                    Log(log, "已还原原有配置并清理备份");
                }
                else if (File.Exists(cfgPath))
                {
                    string txt = File.ReadAllText(cfgPath);
                    if (txt.IndexOf("PCLUnlock", StringComparison.Ordinal) >= 0)
                    {
                        if (!TryDelete(cfgPath, log)) return false;
                        Log(log, "已删除插件生成的 .exe.config");
                    }
                    else
                    {
                        Log(log, ".exe.config 未包含插件项，保持原样");
                    }
                }

                if (File.Exists(dllPath))
                {
                    if (!TryDelete(dllPath, log)) return false;
                    Log(log, "已删除 PCLUnlock.dll");
                }
                else Log(log, "没有残留的 PCLUnlock.dll");

                string unlockLog = Path.Combine(dir, "PCL\\pclunlock.log");
                if (File.Exists(unlockLog)) { try { File.Delete(unlockLog); } catch { } }

                Log(log, "[OK] 卸载完成。");
                return true;
            }
            catch (Exception ex)
            {
                Log(log, "[X] 卸载失败：" + ex.ToString());
                return false;
            }
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 2 && (args[0] == "--install" || args[0] == "--uninstall"))
            {
                StringBuilder log = new StringBuilder();
                bool ok = args[0] == "--install" ? Installer.Install(args[1], log) : Installer.Uninstall(args[1], log);
                bool silent = false;
                for (int i = 0; i < args.Length; i++) if (args[i] == "--silent") silent = true;
                try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pclunlock-tool-cli.log"), log.ToString(), new UTF8Encoding(false)); } catch { }
                if (!silent && args.Length < 4) MessageBox.Show(log.ToString(), "PCL 下载解锁工具", MessageBoxButtons.OK);
                return ok ? 0 : 1;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }

    public class MainForm : Form
    {
        private TextBox txtPath;
        private TextBox txtLog;
        private Button btnInstall;
        private Button btnUninstall;

        public MainForm()
        {
            Text = "PCL2 下载解锁工具";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(620, 390);
            MinimumSize = new Size(560, 340);
            Font = new Font("Microsoft YaHei UI", 9F);
            AllowDrop = true;

            Label lbl = new Label();
            lbl.Text = "PCL2 文件夹或主程序（可直接把 exe 拖进窗口）：";
            lbl.AutoSize = true;
            lbl.Location = new Point(14, 14);
            Controls.Add(lbl);

            txtPath = new TextBox();
            txtPath.Location = new Point(14, 40);
            txtPath.Size = new Size(486, 26);
            txtPath.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(txtPath);

            Button btnBrowse = new Button();
            btnBrowse.Text = "浏览...";
            btnBrowse.Location = new Point(508, 39);
            btnBrowse.Size = new Size(96, 28);
            btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "选择 PCL2 所在文件夹（含 Plain Craft Launcher 2.exe）";
                    if (txtPath.Text.Trim().Length > 0) dlg.SelectedPath = txtPath.Text.Trim();
                    if (dlg.ShowDialog(this) == DialogResult.OK) txtPath.Text = dlg.SelectedPath;
                }
            };
            Controls.Add(btnBrowse);

            btnInstall = new Button();
            btnInstall.Text = "安装解锁";
            btnInstall.Location = new Point(14, 84);
            btnInstall.Size = new Size(150, 34);
            btnInstall.Click += delegate { DoInstall(); };
            Controls.Add(btnInstall);

            btnUninstall = new Button();
            btnUninstall.Text = "卸载还原";
            btnUninstall.Location = new Point(178, 84);
            btnUninstall.Size = new Size(150, 34);
            btnUninstall.Click += delegate { DoUninstall(); };
            Controls.Add(btnUninstall);

            Label tip = new Label();
            tip.Text = "原理：通过 AppDomainManager 注入，把 PCL.ModSecret.HasDeveloperKey 缓存置为 true；不改 PCL2.exe，不依赖版本密钥。";
            tip.Location = new Point(14, 128);
            tip.Size = new Size(592, 34);
            tip.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(tip);

            txtLog = new TextBox();
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.Location = new Point(14, 168);
            txtLog.Size = new Size(592, 208);
            txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(txtLog);

            DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) txtPath.Text = files[0];
            };

            // 管理员模式下 OLE 拖放会被 UIPI 拦截，改用 WM_DROPFILES 通道并放行消息
            Application.AddMessageFilter(new DropMessageFilter(this));
            Load += delegate
            {
                try { NativeDrop.Enable(this); } catch { }
                try
                {
                    if (NativeDrop.IsUserAnAdmin() && tip != null)
                        tip.Text = tip.Text + "\r\n提示：当前为管理员模式，若拖放仍被系统拦截，请用「浏览...」选择文件夹或直接粘贴路径。";
                }
                catch { }
            };

            try
            {
                string selfExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plain Craft Launcher 2.exe");
                if (File.Exists(selfExe)) txtPath.Text = AppDomain.CurrentDomain.BaseDirectory;
            }
            catch { }
        }

        public void SetPath(string p)
        {
            if (txtPath != null && !string.IsNullOrEmpty(p)) txtPath.Text = p.Trim().Trim('"');
        }

        private void DoInstall()
        {
            string input = txtPath.Text.Trim();
            if (input.Length == 0)
            {
                MessageBox.Show(this, "请先选择 PCL2 所在文件夹，或把 PCL2 的 exe 拖进窗口。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            StringBuilder sb = new StringBuilder();
            bool ok = Installer.Install(input, sb);
            txtLog.AppendText(sb.ToString());
            if (ok)
                MessageBox.Show(this, "安装完成。直接启动 PCL2 即可，下载页不再被拦截。\n\n若显示“PCL 没有对当前文件夹的权限”，请确认 .exe.config 中的长路径开关没有被删除。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(this, "安装失败，请看下方日志。", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void DoUninstall()
        {
            string input = txtPath.Text.Trim();
            if (input.Length == 0)
            {
                MessageBox.Show(this, "请先选择 PCL2 所在文件夹，或把 PCL2 的 exe 拖进窗口。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            StringBuilder sb = new StringBuilder();
            bool ok = Installer.Uninstall(input, sb);
            txtLog.AppendText(sb.ToString());
            if (ok)
                MessageBox.Show(this, "已卸载并还原。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(this, "卸载失败，请看下方日志。", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
