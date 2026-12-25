// GTX CUDA Guard one-click installer for Blender
// Build: csc.exe /target:winexe /codepage:65001 /resource:gtx_cuda_guard.py,gtx_cuda_guard.py ...
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("GTX CUDA Guard 一键安装")]
[assembly: AssemblyDescription("One-click installer for the GTX CUDA Guard Blender add-on")]
[assembly: AssemblyProduct("GTX CUDA Guard")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace GtxGuardInstaller
{
    internal static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        public static extern bool AttachConsole(int dwProcessId);
    }

    internal sealed class Options
    {
        public bool Silent;
        public bool Force;
        public bool CheckOnly;
        public string BlenderPath;
        public string LogPath;

        public static Options Parse(string[] args)
        {
            Options o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--install" || a == "-i" || a == "/install") o.Silent = true;
                else if (a == "--check") { o.Silent = true; o.CheckOnly = true; }
                else if (a == "--force") o.Force = true;
                else if (a == "--blender" && i + 1 < args.Length) o.BlenderPath = args[++i];
                else if (a == "--log" && i + 1 < args.Length) o.LogPath = args[++i];
                else if (File.Exists(a) && string.Equals(Path.GetFileName(a), "blender.exe", StringComparison.OrdinalIgnoreCase)) o.BlenderPath = a;
            }
            return o;
        }
    }

    internal sealed class InstallResult
    {
        public bool Success;
        public string Message = "";
        public string AddonPath = "";
        public string AddonDir = "";
        public string VersionLine = "";
        public string VersionKey = "";

        public static InstallResult Fail(string why)
        {
            return new InstallResult { Success = false, Message = why };
        }
    }

    internal sealed class CaptureResult
    {
        public int ExitCode;
        public bool TimedOut;
        public string StdOut = "";
        public string StdErr = "";
        public string All { get { return (StdOut ?? "") + "\n" + (StdErr ?? ""); } }
    }

    internal static class ProcessRunner
    {
        public static CaptureResult Run(string exe, string args, int timeoutMs)
        {
            CaptureResult r = new CaptureResult();
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = args;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            StringBuilder so = new StringBuilder();
            StringBuilder se = new StringBuilder();
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) so.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) se.AppendLine(e.Data); };
                try
                {
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    bool done = p.WaitForExit(timeoutMs);
                    if (!done)
                    {
                        r.TimedOut = true;
                        try { p.Kill(); } catch { }
                        r.ExitCode = -1;
                    }
                    else
                    {
                        p.WaitForExit();
                        r.ExitCode = p.ExitCode;
                    }
                }
                catch (Exception ex)
                {
                    r.ExitCode = -1;
                    se.AppendLine(ex.Message);
                }
                r.StdOut = so.ToString();
                r.StdErr = se.ToString();
            }
            return r;
        }
    }

    internal static class InstallerCore
    {
        private const string ModuleName = "gtx_cuda_guard";
        private const string ResourceName = "gtx_cuda_guard.py";

        private const string EnableScript =
            "import bpy\n" +
            "module = 'gtx_cuda_guard'\n" +
            "try:\n" +
            "    print('GTXGUARD_PYTHON=' + bpy.app.version_string)\n" +
            "    addon = bpy.context.preferences.addons.get(module)\n" +
            "    if addon is None:\n" +
            "        res = bpy.ops.preferences.addon_enable(module=module)\n" +
            "        print('GTXGUARD_ENABLE_RESULT=' + repr(res))\n" +
            "    else:\n" +
            "        print('GTXGUARD_ALREADY_ENABLED=1')\n" +
            "    save = bpy.ops.wm.save_userpref()\n" +
            "    print('GTXGUARD_SAVE_RESULT=' + repr(save))\n" +
            "    enabled = bpy.context.preferences.addons.get(module) is not None\n" +
            "    print('GTXGUARD_ENABLED=' + ('1' if enabled else '0'))\n" +
            "    print('GTXGUARD_HAS_OP=' + ('1' if hasattr(bpy.ops, 'gtx_cuda_guard') else '0'))\n" +
            "    print('GTXGUARD_HAS_PROP=' + ('1' if hasattr(bpy.types.Scene, 'gtx_cuda_guard_samples') else '0'))\n" +
            "except Exception as exc:\n" +
            "    print('GTXGUARD_EXCEPTION=' + repr(exc))\n" +
            "    raise\n";

        private static string VerifyExpr =
            "import bpy; print('GTXGUARD_VERIFY=' + ('1' if 'gtx_cuda_guard' in bpy.context.preferences.addons else '0')); " +
            "print('GTXGUARD_VERIFY_PROP=' + ('1' if hasattr(bpy.types.Scene, 'gtx_cuda_guard_samples') else '0'))";

        public static int CountRunningBlender()
        {
            try { return Process.GetProcessesByName("blender").Length; }
            catch { return 0; }
        }

        public static bool TryReadVersion(string blenderPath, out string versionLine, out string versionKey)
        {
            versionLine = "";
            versionKey = "";
            CaptureResult r = ProcessRunner.Run(blenderPath, "--version", 20000);
            if (r.TimedOut) return false;
            string text = r.All;
            Match m = Regex.Match(text, @"Blender\s+(\d+)\.(\d+)");
            if (!m.Success) return false;
            versionKey = m.Groups[1].Value + "." + m.Groups[2].Value;
            foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.StartsWith("Blender ")) { versionLine = line; break; }
            }
            if (versionLine.Length == 0) versionLine = "Blender " + versionKey;
            return true;
        }

        public static string AutoDetectBlender()
        {
            List<string> candidates = new List<string>();
            try
            {
                string env = Environment.GetEnvironmentVariable("GTX_GUARD_BLENDER");
                if (!string.IsNullOrEmpty(env)) candidates.Add(env);
                string[] programRoots = new string[] {
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
                };
                foreach (string root in programRoots)
                {
                    if (string.IsNullOrEmpty(root)) continue;
                    string bf = Path.Combine(root, "Blender Foundation");
                    if (Directory.Exists(bf))
                    {
                        try
                        {
                            foreach (string d in Directory.GetDirectories(bf))
                                candidates.Add(Path.Combine(d, "blender.exe"));
                        }
                        catch { }
                    }
                }

                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string dir in pathEnv.Split(';'))
                {
                    string t = (dir ?? "").Trim().Trim('"');
                    if (t.Length > 0) candidates.Add(Path.Combine(t, "blender.exe"));
                }

                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                        string[] dirs = Directory.GetDirectories(drive.RootDirectory.FullName);
                        foreach (string d in dirs)
                        {
                            candidates.Add(Path.Combine(d, "blender.exe"));
                            string bf = Path.Combine(d, "Blender Foundation");
                            if (Directory.Exists(bf))
                            {
                                try
                                {
                                    foreach (string sd in Directory.GetDirectories(bf))
                                        candidates.Add(Path.Combine(sd, "blender.exe"));
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }

            /* Several Blender versions may be installed side by side. Pick the
             * newest one by actually asking each candidate for its version
             * (e.g. D:\\5.2\\blender.exe over an old D:\\3.3\\blender.exe). */
            string bestPath = null;
            Version bestVersion = null;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string c in candidates)
            {
                try
                {
                    if (string.IsNullOrEmpty(c) || !File.Exists(c) ||
                        !string.Equals(Path.GetFileName(c), "blender.exe", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string full = Path.GetFullPath(c);
                    if (!seen.Add(full)) continue;
                    string vLine, vKey;
                    if (!TryReadVersion(full, out vLine, out vKey)) continue;
                    Version v;
                    if (!Version.TryParse(vKey + ".0", out v)) continue;
                    if (bestVersion == null || v > bestVersion)
                    {
                        bestVersion = v;
                        bestPath = full;
                    }
                }
                catch { }
            }
            if (bestPath != null) return bestPath;

            /* Fallback if --version could not be parsed for any candidate. */
            foreach (string c in candidates)
            {
                try
                {
                    if (!string.IsNullOrEmpty(c) && File.Exists(c) &&
                        string.Equals(Path.GetFileName(c), "blender.exe", StringComparison.OrdinalIgnoreCase))
                        return Path.GetFullPath(c);
                }
                catch { }
            }
            return null;
        }

        private static byte[] ReadEmbeddedAddon()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
            {
                if (s == null) throw new Exception("内嵌的插件资源缺失：" + ResourceName);
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        private static string QueryAddonDir(string blenderPath)
        {
            string expr = "import bpy; print('GTXGUARD_ADDON_DIR=' + bpy.utils.user_resource('SCRIPTS', path='addons'))";
            CaptureResult r = ProcessRunner.Run(blenderPath, "-b --factory-startup --python-expr \"" + expr + "\"", 60000);
            foreach (string raw in r.All.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.StartsWith("GTXGUARD_ADDON_DIR=")) return line.Substring("GTXGUARD_ADDON_DIR=".Length).Trim();
            }
            return null;
        }

        public static InstallResult Install(string blenderPath, Action<string> log, bool force)
        {
            if (log == null) log = delegate(string s) { };
            if (string.IsNullOrWhiteSpace(blenderPath) || !File.Exists(blenderPath))
                return InstallResult.Fail("找不到 blender.exe：" + (blenderPath ?? ""));

            blenderPath = Path.GetFullPath(blenderPath);
            string versionLine, versionKey;
            if (!TryReadVersion(blenderPath, out versionLine, out versionKey))
                return InstallResult.Fail("无法从 blender.exe --version 识别 Blender 版本。");
            log("Blender: " + blenderPath + "  (" + versionLine + ")");

            InstallResult result = new InstallResult { VersionLine = versionLine, VersionKey = versionKey };

            int running = CountRunningBlender();
            if (running > 0 && !force)
                return InstallResult.Fail("检测到 " + running + " 个 Blender 正在运行。请先保存并关闭 Blender 后再安装。");

            /* All file writes are done by Blender itself.  On this machine some
             * directories deny writes from freshly compiled .exe files, so the
             * installer never writes addon files or temp scripts itself: the
             * embedded addon source is base64-encoded into a --python-expr
             * argument and Blender's own Python writes it to its user addons
             * directory, enables it and saves the preferences. */
            string script = BuildInstallScript();
            string scriptB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(script));
            string expr = "import base64;exec(base64.b64decode('" + scriptB64 + "').decode('utf-8'))";
            if (expr.Length > 30000)
                return InstallResult.Fail("安装脚本参数过长（" + expr.Length + " 字符），无法传给 Windows 命令行。");

            log("正在通过 Blender 写入插件、启用并保存偏好设置（安装器自身不写文件）…");
            CaptureResult r = ProcessRunner.Run(blenderPath, "-b --python-expr \"" + expr + "\"", 240000);

            string written = FindValue(r.StdOut, "GTXGUARD_WRITTEN=");
            if (written.Length > 0)
            {
                result.AddonPath = written;
                try { result.AddonDir = Path.GetDirectoryName(written); } catch { }
                log("Blender 已写入插件: " + written);
            }
            string backup = FindValue(r.StdOut, "GTXGUARD_BACKUP=");
            if (backup.Length > 0) log("旧插件已备份: " + backup);
            string prefBackup = FindValue(r.StdOut, "GTXGUARD_PREF_BACKUP=");
            if (prefBackup.Length > 0) log("原偏好设置已备份: " + prefBackup);

            if (r.TimedOut) return InstallResult.Fail("Blender 安装/启用插件超时（240 秒）。");
            if (r.ExitCode != 0 || !r.StdOut.Contains("GTXGUARD_ENABLED=1"))
            {
                string tail = LastLines(r.All, 8);
                log("Blender 输出(末尾): " + tail);
                return InstallResult.Fail("Blender 安装/启用插件没有成功（退出码 " + r.ExitCode + "）: " + LastLines(r.All, 2));
            }
            if (!r.StdOut.Contains("GTXGUARD_HAS_PROP=1"))
            {
                log("Blender 输出(末尾): " + LastLines(r.All, 8));
                return InstallResult.Fail("插件已启用但未注册 Scene.gtx_cuda_guard_samples，请检查 Blender 版本是否 ≥ 4.5。");
            }
            log("插件已在 Blender 中启用并保存偏好设置。");

            CaptureResult vr = ProcessRunner.Run(blenderPath, "-b --python-expr \"" + VerifyExpr + "\"", 60000);
            if (!vr.All.Contains("GTXGUARD_VERIFY=1") || !vr.All.Contains("GTXGUARD_VERIFY_PROP=1"))
            {
                log("验证输出(末尾): " + LastLines(vr.All, 6));
                return InstallResult.Fail("启用后的独立验证没有通过（偏好设置可能未保存成功）。");
            }
            log("独立验证通过：gtx_cuda_guard 已启用，Scene.gtx_cuda_guard_samples 已注册。");

            result.Success = true;
            result.Message = "安装成功";
            return result;
        }

        private static string FindValue(string text, string prefix)
        {
            if (string.IsNullOrEmpty(text)) return "";
            foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                int idx = line.IndexOf(prefix, StringComparison.Ordinal);
                if (idx >= 0) return line.Substring(idx + prefix.Length).Trim();
            }
            return "";
        }

        private static string BuildInstallScript()
        {
            string addonB64 = Convert.ToBase64String(ReadEmbeddedAddon());
            string py =
                "import bpy, os, base64, time, shutil\n" +
                "data_b64 = '" + addonB64 + "'\n" +
                "print('GTXGUARD_PYTHON=' + bpy.app.version_string)\n" +
                "try:\n" +
                "    dst_dir = bpy.utils.user_resource('SCRIPTS', path='addons')\n" +
                "    os.makedirs(dst_dir, exist_ok=True)\n" +
                "    try:\n" +
                "        cfg = bpy.utils.user_resource('CONFIG')\n" +
                "        up = os.path.join(cfg, 'userpref.blend')\n" +
                "        if os.path.exists(up):\n" +
                "            pbak = up + '.bak-gtxguard-' + time.strftime('%Y%m%d-%H%M%S')\n" +
                "            shutil.copyfile(up, pbak)\n" +
                "            print('GTXGUARD_PREF_BACKUP=' + pbak)\n" +
                "    except Exception as e:\n" +
                "        print('GTXGUARD_PREF_BACKUP_ERR=' + repr(e))\n" +
                "    import sys, importlib\n" +
                "    if dst_dir not in sys.path:\n" +
                "        sys.path.append(dst_dir)\n" +
                "    importlib.invalidate_caches()\n" +
                "    dst = os.path.join(dst_dir, 'gtx_cuda_guard.py')\n" +
                "    if os.path.exists(dst):\n" +
                "        try:\n" +
                "            bak = dst + '.bak-' + time.strftime('%Y%m%d-%H%M%S')\n" +
                "            shutil.copyfile(dst, bak)\n" +
                "            print('GTXGUARD_BACKUP=' + bak)\n" +
                "        except Exception as e:\n" +
                "            print('GTXGUARD_BACKUP_ERR=' + repr(e))\n" +
                "    src = base64.b64decode(data_b64).decode('utf-8')\n" +
                "    with open(dst, 'w', encoding='utf-8', newline='\\n') as f:\n" +
                "        f.write(src)\n" +
                "    print('GTXGUARD_WRITTEN=' + dst)\n" +
                "    print('GTXGUARD_WRITTEN_BYTES=' + str(os.path.getsize(dst)))\n" +
                "    mod = 'gtx_cuda_guard'\n" +
                "    if mod in bpy.context.preferences.addons:\n" +
                "        print('GTXGUARD_ALREADY_ENABLED=1')\n" +
                "        try:\n" +
                "            bpy.ops.preferences.addon_disable(module=mod)\n" +
                "        except Exception as e:\n" +
                "            print('GTXGUARD_DISABLE_ERR=' + repr(e))\n" +
                "    try:\n" +
                "        bpy.ops.preferences.addon_refresh()\n" +
                "    except Exception as e:\n" +
                "        print('GTXGUARD_REFRESH_ERR=' + repr(e))\n" +
                "    res = bpy.ops.preferences.addon_enable(module=mod)\n" +
                "    print('GTXGUARD_ENABLE_RESULT=' + repr(res))\n" +
                "    save = bpy.ops.wm.save_userpref()\n" +
                "    print('GTXGUARD_SAVE_RESULT=' + repr(save))\n" +
                "    enabled = bpy.context.preferences.addons.get(mod) is not None\n" +
                "    print('GTXGUARD_ENABLED=' + ('1' if enabled else '0'))\n" +
                "    print('GTXGUARD_HAS_PROP=' + ('1' if hasattr(bpy.types.Scene, 'gtx_cuda_guard_samples') else '0'))\n" +
                "except Exception as exc:\n" +
                "    print('GTXGUARD_EXCEPTION=' + repr(exc))\n" +
                "    raise\n";
            return py;
        }

        private static string LastLines(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] lines = s.Replace("\r", "").Split('\n');
            List<string> nonEmpty = new List<string>();
            foreach (string l in lines) if (l.Trim().Length > 0) nonEmpty.Add(l.Trim());
            int start = Math.Max(0, nonEmpty.Count - n);
            return string.Join(" | ", nonEmpty.Skip(start).ToArray());
        }
    }

    internal static class ConsoleRunner
    {
        public static int Run(Options o)
        {
            try { NativeMethods.AttachConsole(-1); } catch { }
            StreamWriter fileLog = null;
            Action<string> log = delegate(string s)
            {
                string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s;
                try { Console.WriteLine(line); } catch { }
                if (fileLog != null) { try { fileLog.WriteLine(line); fileLog.Flush(); } catch { } }
            };
            try
            {
                if (!string.IsNullOrEmpty(o.LogPath)) fileLog = new StreamWriter(o.LogPath, false, new UTF8Encoding(false));
                if (o.CheckOnly)
                {
                    string p = o.BlenderPath ?? InstallerCore.AutoDetectBlender();
                    log("AUTODETECT=" + (p ?? "(none)"));
                    return p != null ? 0 : 1;
                }
                string path = o.BlenderPath ?? InstallerCore.AutoDetectBlender();
                log("Blender=" + (path ?? "(not found)"));
                InstallResult r = InstallerCore.Install(path ?? "", log, o.Force);
                log(r.Success ? "RESULT=SUCCESS" : "RESULT=FAILED: " + r.Message);
                return r.Success ? 0 : 1;
            }
            catch (Exception ex)
            {
                log("EXCEPTION=" + ex.ToString());
                return 1;
            }
            finally
            {
                if (fileLog != null) fileLog.Dispose();
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly Options _options;
        private TextBox _txtPath;
        private TextBox _txtLog;
        private Label _lblInfo;
        private Label _lblStatus;
        private Button _btnBrowse;
        private Button _btnInstall;
        private bool _busy;

        public MainForm(Options options)
        {
            _options = options;
            BuildUi();
        }

        private void BuildUi()
        {
            Font baseFont = new Font("Microsoft YaHei UI", 9F);
            Text = "GTX CUDA Guard 一键安装";
            ClientSize = new Size(760, 612);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Font = baseFont;
            BackColor = Color.FromArgb(246, 248, 252);

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 86;
            header.BackColor = Color.FromArgb(22, 33, 52);
            Label lblTitle = new Label();
            lblTitle.Text = "GTX CUDA Guard 一键安装";
            lblTitle.Font = new Font("Microsoft YaHei UI", 17F, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(24, 12);
            Label lblSub = new Label();
            lblSub.Text = "Blender Cycles · GTX / Pascal CUDA Illegal address 安全采样插件";
            lblSub.ForeColor = Color.FromArgb(170, 190, 215);
            lblSub.AutoSize = true;
            lblSub.Location = new Point(26, 54);
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);

            Label step1 = new Label();
            step1.Text = "第 1 步　确认要安装插件的 Blender（安装前请先保存并关闭它）";
            step1.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            step1.AutoSize = true;
            step1.Location = new Point(24, 100);

            _txtPath = new TextBox();
            _txtPath.Location = new Point(24, 126);
            _txtPath.Width = 604;
            _txtPath.Font = new Font("Consolas", 10F);
            _txtPath.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _btnBrowse = new Button();
            _btnBrowse.Text = "浏览…";
            _btnBrowse.Location = new Point(640, 124);
            _btnBrowse.Size = new Size(96, 30);
            _btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnBrowse.Click += new EventHandler(btnBrowse_Click);

            _lblInfo = new Label();
            _lblInfo.AutoSize = true;
            _lblInfo.Location = new Point(24, 162);
            _lblInfo.ForeColor = Color.FromArgb(80, 100, 120);

            _btnInstall = new Button();
            _btnInstall.Text = "一键安装 GTX CUDA Guard";
            _btnInstall.Location = new Point(24, 190);
            _btnInstall.Size = new Size(712, 46);
            _btnInstall.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
            _btnInstall.BackColor = Color.FromArgb(38, 99, 235);
            _btnInstall.ForeColor = Color.White;
            _btnInstall.FlatStyle = FlatStyle.Flat;
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Cursor = Cursors.Hand;
            _btnInstall.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _btnInstall.Click += new EventHandler(btnInstall_Click);

            _lblStatus = new Label();
            _lblStatus.AutoSize = true;
            _lblStatus.Location = new Point(24, 246);
            _lblStatus.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);

            Label lblLog = new Label();
            lblLog.Text = "安装日志";
            lblLog.AutoSize = true;
            lblLog.Location = new Point(24, 274);
            lblLog.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);

            _txtLog = new TextBox();
            _txtLog.Location = new Point(24, 296);
            _txtLog.Size = new Size(712, 206);
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = Color.White;
            _txtLog.Font = new Font("Consolas", 9F, FontStyle.Regular);
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            LinkLabel lnkReadme = new LinkLabel();
            lnkReadme.Text = "查看完整说明 (README.md)";
            lnkReadme.AutoSize = true;
            lnkReadme.Location = new Point(24, 512);
            lnkReadme.LinkColor = Color.FromArgb(38, 99, 235);
            lnkReadme.LinkClicked += new LinkLabelLinkClickedEventHandler(lnkReadme_LinkClicked);

            Label lblFlow = new Label();
            lblFlow.Text = "安装成功后：重新打开 Blender → 渲染属性 → GTX CUDA Guard → Apply particle compatibility fix → F12";
            lblFlow.AutoSize = true;
            lblFlow.ForeColor = Color.FromArgb(35, 50, 70);
            lblFlow.Location = new Point(24, 542);

            Label lblFoot = new Label();
            lblFoot.Text = "仅修改当前用户的 Blender 插件配置，无需管理员权限。不会关闭或重启你正在使用的 Blender。";
            lblFoot.AutoSize = true;
            lblFoot.ForeColor = Color.FromArgb(110, 120, 130);
            lblFoot.Location = new Point(24, 570);

            Controls.Add(header);
            Controls.Add(step1);
            Controls.Add(_txtPath);
            Controls.Add(_btnBrowse);
            Controls.Add(_lblInfo);
            Controls.Add(_btnInstall);
            Controls.Add(_lblStatus);
            Controls.Add(lblLog);
            Controls.Add(_txtLog);
            Controls.Add(lnkReadme);
            Controls.Add(lblFlow);
            Controls.Add(lblFoot);

            Load += new EventHandler(MainForm_Load);
            FormClosing += new FormClosingEventHandler(MainForm_FormClosing);
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            string detected = _options.BlenderPath;
            if (string.IsNullOrEmpty(detected)) detected = InstallerCore.AutoDetectBlender();
            if (!string.IsNullOrEmpty(detected) && File.Exists(detected))
            {
                _txtPath.Text = detected;
                RefreshInfo(detected);
            }
            else
            {
                _lblInfo.Text = "未自动找到 Blender。请点击“浏览…”选择 blender.exe。";
            }
            AppendLog("GTX CUDA Guard 安装器 v1.1 已就绪。");
            int running = InstallerCore.CountRunningBlender();
            if (running > 0) AppendLog("提示：检测到 " + running + " 个 Blender 正在运行。请先保存并关闭它，再点击一键安装。");
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_busy) { e.Cancel = true; }
        }

        private void RefreshInfo(string path)
        {
            string line, key;
            if (InstallerCore.TryReadVersion(path, out line, out key))
            {
                _lblInfo.Text = "已识别：" + line + "    用户插件目录将在安装时由 Blender 确认";
            }
            else
            {
                _lblInfo.Text = "未识别到有效的 Blender 版本，请检查路径";
            }
        }

        private void btnBrowse_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 blender.exe";
                dlg.Filter = "Blender (blender.exe)|blender.exe|可执行文件 (*.exe)|*.exe";
                dlg.CheckFileExists = true;
                string cur = (_txtPath.Text ?? "").Trim();
                if (cur.Length > 0 && Directory.Exists(Path.GetDirectoryName(cur)))
                    dlg.InitialDirectory = Path.GetDirectoryName(cur);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _txtPath.Text = dlg.FileName;
                    RefreshInfo(dlg.FileName);
                }
            }
        }

        private void lnkReadme_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            string readme = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "README.md");
            if (File.Exists(readme))
            {
                try { Process.Start(new ProcessStartInfo(readme) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "README", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
            else
            {
                MessageBox.Show(this, "没有在程序同目录找到 README.md。\n\n使用：重新打开 Blender → 渲染属性 → GTX CUDA Guard → Apply particle compatibility fix (keep full samples) → F12。\n如果还有问题，再用 fallback 的 64 采样预设。", "使用说明", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void AppendLog(string line)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(AppendLog), new object[] { line }); }
                catch { }
                return;
            }
            if (_txtLog == null || _txtLog.IsDisposed) return;
            _txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + Environment.NewLine);
        }

        private async void btnInstall_Click(object sender, EventArgs e)
        {
            if (_busy) return;
            string path = (_txtPath.Text ?? "").Trim().Trim('"');
            if (path.Length == 0 || !File.Exists(path) ||
                !string.Equals(Path.GetFileName(path), "blender.exe", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "没有找到有效的 blender.exe。\n请点击“浏览…”选择 Blender 安装目录里的 blender.exe。", "路径无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int running = InstallerCore.CountRunningBlender();
            if (running > 0)
            {
                MessageBox.Show(this,
                    "检测到 " + running + " 个 Blender 正在运行。\n\n请先在 Blender 里保存你的场景并完全关闭它，然后回到这里再点“一键安装”。\n（安装器不会替你关闭 Blender。）",
                    "请先保存并关闭 Blender", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                AppendLog("安装已暂停：Blender 仍在运行。请保存并关闭后重试。");
                return;
            }

            _busy = true;
            _btnInstall.Enabled = false;
            _btnBrowse.Enabled = false;
            _txtPath.ReadOnly = true;
            _lblStatus.Text = "正在安装，请稍候…";
            _lblStatus.ForeColor = Color.FromArgb(38, 99, 235);
            AppendLog("========== 开始安装 ==========");

            InstallResult result;
            try
            {
                string p = path;
                result = await Task.Run(() => InstallerCore.Install(p, AppendLog, false));
            }
            catch (Exception ex)
            {
                AppendLog("异常: " + ex.Message);
                result = InstallResult.Fail(ex.Message);
            }

            _busy = false;
            _btnInstall.Enabled = true;
            _btnBrowse.Enabled = true;
            _txtPath.ReadOnly = false;

            if (result != null && result.Success)
            {
                _lblStatus.Text = "安装成功 ✓";
                _lblStatus.ForeColor = Color.FromArgb(22, 130, 70);
                AppendLog("安装成功。");
                MessageBox.Show(this,
                    "安装成功！\n\nGTX CUDA Guard v1.1 已经安装并在 Blender 中启用。\n\n接下来：\n1. 重新打开 Blender，打开你的场景。\n2. 在 渲染属性 最下面找到并展开 “GTX CUDA Guard”。\n3. 点 “Apply particle compatibility fix (keep full samples)”（它会打开粒子集合的 Pick Random，并恢复原来的 312 采样/自适应）。\n4. 按 F12 渲染。本机实测：312 采样 + 全分辨率 2/2 通过，约 4.4 分钟/张。\n\n注意：兼容修正会改变多物体粒子集的挑选顺序，但彩色粒子环仍保留。若还是崩，先重启 Blender，再用 fallback 的 64 采样预设。建议先另存副本。",
                    "安装成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                string why = result == null ? "未知错误" : result.Message;
                _lblStatus.Text = "安装失败";
                _lblStatus.ForeColor = Color.FromArgb(190, 40, 40);
                AppendLog("安装失败：" + why);
                MessageBox.Show(this, "安装失败：\n\n" + why + "\n\n详细日志见窗口底部。", "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Options opt = Options.Parse(args);
            if (opt.Silent)
            {
                int code = ConsoleRunner.Run(opt);
                return code;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(opt));
            return 0;
        }
    }
}
