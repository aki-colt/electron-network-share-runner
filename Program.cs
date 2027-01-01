using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;

internal static class Program
{
    const string Title = "Electron Network Share Runner";

    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HomeNAS", "Electron");
    static string trace = "";
    static void Log(string msg) { try { File.AppendAllText(trace, DateTime.Now.ToString("s") + " " + msg + Environment.NewLine); } catch { } }
    static void Check(bool ok, string msg) { if (!ok) throw new InvalidOperationException(msg); }
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetGetConnection(string drive, StringBuilder dest, ref int length);
    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static string Pick()
    {
        using var pick = new OpenFileDialog { Title = "Electron Network Share Runner · 选择应用 EXE", Filter = "Electron 应用|*.exe", InitialDirectory = @"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", RestoreDirectory = true };
        return pick.ShowDialog() == DialogResult.OK ? pick.FileName : "";
    }
    // Resolve mapped drives in the caller's session before asking for a link.
    // A drive letter may not exist in the elevated session used by mklink.
    static string ResolveApp(string input)
    {
        string path = Path.GetFullPath(input.TrimEnd('"'));
        Check(!path.StartsWith(@"\\?\") && !path.StartsWith(@"\\.\"), "请选择普通文件路径或 UNC 共享。");
        if (!path.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
        {
            int length = 32768;
            var remote = new StringBuilder(length);
            int status = WNetGetConnection(path[..2], remote, ref length);
            Check(status == 0 && remote.ToString().StartsWith(@"\\"), "无法解析网络映射，请检查连接或使用 UNC 路径。");
            path = Path.Combine(remote.ToString(), path[3..]);
        }
        if (File.Exists(path) && Same(Path.GetExtension(path), ".exe"))
            path = Path.GetDirectoryName(path)!;
        Check(Directory.Exists(path) && File.Exists(Path.Combine(path, "resources", "app.asar")),
              "未找到标准 Electron 的 resources\\app.asar。");
        return Path.TrimEndingDirectorySeparator(path);
    }
    static string VersionOf(string dir)
    {
        var file = Path.Combine(dir, "version");
        Check(File.Exists(file) && new FileInfo(file).Length < 64, "未找到有效的 version 文件。");
        var v = File.ReadAllText(file).Trim();
        Check(Regex.IsMatch(v, @"^[1-9][0-9]{0,2}\.[0-9]{1,3}\.[0-9]{1,3}$"), "不支持该 Electron 版本格式。");
        return v;
    }
    static bool Valid(string dir, string v) => File.Exists(Path.Combine(dir, "electron.exe")) && File.Exists(Path.Combine(dir, "resources", "default_app.asar")) && VersionOf(dir) == v && FileVersionInfo.GetVersionInfo(Path.Combine(dir, "electron.exe")).FileVersion == v;
    static void EnsureRuntime(string dir, string v)
    {
        if (Directory.Exists(dir)) { Check(Valid(dir, v), "本地运行时不完整，未覆盖。"); Log("reuse " + v); return; }
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(6) };
        string url = "https://github.com/electron/electron/releases/download/v" + v + "/", name = "electron-v" + v + "-win32-x64.zip";
        string expected = v switch
        {
            "24.8.8" => "D8F4EE0A5AE4287AE242C42D424649FA264A7BA0F6E0375290BF7409B66794D0",
            "35.7.5" => "B87B2D6167845ECE1D373EB37F5CE49868A07EC90203DE44B6BD415D6C673C6D",
            _ => Regex.Match(http.GetStringAsync(url + "SHASUMS256.txt").GetAwaiter().GetResult(), @"(?m)^([a-fA-F0-9]{64}) +\*?" + Regex.Escape(name) + @"\r?$").Groups[1].Value
        };
        Check(expected.Length == 64, "官方校验信息不可用。");
        string stage = Path.Combine(Root, ".install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            Log("download " + v); string zip = Path.Combine(stage, "runtime.zip");
            using (var input = http.GetStreamAsync(url + name).GetAwaiter().GetResult()) using (var file = File.Create(zip)) input.CopyTo(file);
            using (var file = File.OpenRead(zip)) Check(Same(Convert.ToHexString(SHA256.HashData(file)), expected), "下载校验失败。");
            var unpack = Path.Combine(stage, "runtime"); ZipFile.ExtractToDirectory(zip, unpack);
            Check(Valid(unpack, v), "版本校验失败。");
            Directory.Move(unpack, dir); Log("installed verified " + v);
        }
        finally { Directory.Delete(stage, true); }
    }
    static void Unlink(string link, string target)
    {
        var item = new DirectoryInfo(link);
        if (item.LinkTarget == null && !Directory.Exists(link) && !File.Exists(link)) return;
        Check(Path.IsPathFullyQualified(target) && target.EndsWith(@"\data", StringComparison.OrdinalIgnoreCase) && Same(item.LinkTarget ?? "", target), "data 目标已变化，保留现场。");
        Directory.Delete(link, false); Log("unlinked data");
    }
    static void Link(string link, string target)
    {
        try { Directory.CreateSymbolicLink(link, target); }
        catch (Exception e) when (e is UnauthorizedAccessException || e is IOException)
        {
            Check(Regex.IsMatch(link + target, @"^[\p{L}\p{N}\p{M}._ :\\～〜ー()（）【】\[\]。-]+$"), "路径含命令特殊字符，不会请求提权。");
            Check(!Directory.Exists(link) && new DirectoryInfo(link).LinkTarget == null, "data 已存在。");
            var si = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c mklink /D \"" + link + "\" \"" + target + "\"") { UseShellExecute = true, Verb = "runas" };
            using var helper = Process.Start(si)!; helper.WaitForExit(); Check(helper.ExitCode == 0, "目录链接创建失败。");
        }
        Check(Same(new DirectoryInfo(link).LinkTarget ?? "", target) && Directory.Exists(link), "目录链接验证失败。");
        Log("linked data");
    }
    static bool Busy(string exe)
    {
        foreach (var proc in Process.GetProcessesByName("electron")) using (proc) { try { if (Same(proc.MainModule?.FileName ?? "", exe)) return true; } catch (System.ComponentModel.Win32Exception) { if (!proc.HasExited) return true; } catch (InvalidOperationException) { } }
        return false;
    }
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        try
        {
            Check(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator), "应用只能以普通用户身份启动。");
            if (args.Length == 2 && args[0] == "--check") { try { string test = ResolveApp(args[1]); string ver = VersionOf(test); return Valid(Path.Combine(Root, ver), ver) ? 0 : 2; } catch { return 3; } }
            if (args.Length == 0) args = new[] { Pick() };
            if (args.Length != 1) return 2; if (args[0] == "") return 0;
            string game = ResolveApp(args[0]), v = VersionOf(game);
            Directory.CreateDirectory(Root); trace = Path.Combine(Root, "runner.log");
            using var gate = new Mutex(false, @"Local\ElectronNetworkShareRunner-" + v);
            try { Check(gate.WaitOne(0), "同版本已有应用运行，请先退出。"); } catch (AbandonedMutexException) { }
            string dir = Path.Combine(Root, v), exe = Path.Combine(dir, "electron.exe"), link = Path.Combine(dir, "data"), journal = Path.Combine(Root, v + ".link");
            EnsureRuntime(dir, v); Check(!Busy(exe), "本版本仍有进程，暂不切换资源。");
            if (File.Exists(journal)) { Unlink(link, File.ReadAllText(journal)); File.Delete(journal); }
            Check(new DirectoryInfo(link).LinkTarget == null && !File.Exists(link) && !Directory.Exists(link), "本地运行时中存在未受管理的 data，已停止以防覆盖。");
            string target = Path.Combine(game, "data");
            bool need = Directory.Exists(target); Log("start " + v + " externalData=" + need);
            try
            {
                if (need) { File.WriteAllText(journal, target); Link(link, target); }
                var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = game };
                info.ArgumentList.Add(Path.Combine(game, "resources", "app.asar"));
                using var p = Process.Start(info)!; Log("pid " + p.Id); p.WaitForExit(); Log("exit " + p.ExitCode);
                Check(p.ExitCode == 0, "程序退出代码 " + p.ExitCode + "。请检查应用版本及其资源路径。");
            }
            finally
            {
                if (need && File.Exists(journal))
                {
                    for (int i = 0; i < 30 && Busy(exe); i++) Thread.Sleep(300);
                    Check(!Busy(exe), "仍有进程，待下次启动时清理链接。");
                    Unlink(link, target); File.Delete(journal);
                }
            }
            return 0;
        }
        catch (Exception e) { Log("ERROR " + e.GetType().Name + " " + e.HResult); MessageBox.Show(e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
    }
}
