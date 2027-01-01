using System.Text.Json;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Diagnostics;

internal static partial class Program
{
    static bool Reserved(string name) => Same(name, "resources") || Same(name, "locales");
    static bool SafeName(string name) =>
        !string.IsNullOrWhiteSpace(name) && !Reserved(name) &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.TrimEnd('.', ' ') == name &&
        !Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]|CONIN\$|CONOUT\$) *(?:\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string[] Candidates(string game)
    {
        // Do not silently skip inaccessible directories or redirect through other links.
        var dirs = new DirectoryInfo(game).EnumerateDirectories()
            .Where(d => !Reserved(d.Name) && !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(d => d.Name).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        Check(dirs.Distinct(StringComparer.OrdinalIgnoreCase).Count() == dirs.Length, "有仅大小写不同的目录，无法安全映射。");
        return dirs;
    }

    static string[]? Choose(string[] names)
    {
        using var form = new Form { Text = Title + " · 选择要映射的同级目录", Width = 480, Height = 410, StartPosition = FormStartPosition.CenterScreen };
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true };
        foreach (var name in names) list.Items.Add(name, true);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 45, FlowDirection = FlowDirection.RightToLeft };
        var ok = new Button { Text = "启动", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange(new Control[]{ok, cancel});
        form.Controls.Add(list);
        form.Controls.Add(buttons);
        form.Controls.Add(new Label { Text = "取消勾选的目录不会映射。请保留游戏使用的存档目录。", Dock = DockStyle.Top, Height = 36 });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog() == DialogResult.OK ? list.CheckedItems.Cast<string>().ToArray() : null;
    }

    static void CheckRuntime(string dir)
    {
        Check(Directory.Exists(dir), "运行时不存在。");
        for (DirectoryInfo? d = new(dir); d != null; d = d.Parent)
            Check(!d.Attributes.HasFlag(FileAttributes.ReparsePoint), "运行时路径包含重解析点，已停止。");
    }

    static void CheckTargets(string dir, string[] targets)
    {
        CheckRuntime(dir);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string target in targets)
        {
            string name = Path.GetFileName(target);
            Check(SafeName(name) && seen.Add(name) && Path.IsPathFullyQualified(target)
                && !target.StartsWith(@"\\?\") && !target.StartsWith(@"\\.\")
                && Same(Path.GetFullPath(target), target), "不支持的目录路径。");
        }
    }

    static void CreateLinks(string dir, string[] targets)
    {
        CheckTargets(dir, targets);
        foreach (string target in targets)
            Directory.CreateSymbolicLink(Path.Combine(dir, Path.GetFileName(target)), target);
    }

    // Only handles link creation inside the current user's existing version
    // directory. Never launch the app, parse its files or delete anything here.
    static int LinkHelper(string[] args)
    {
        if (args.Length < 3 || !Regex.IsMatch(args[1], @"^[1-9][0-9]{0,2}\.[0-9]{1,3}\.[0-9]{1,3}\z")) return 2;
        try { CreateLinks(Path.Combine(Root, args[1]), args[2..]); return 0; }
        catch { return 1; }
    }

    static void Map(string dir, string v, string[] targets)
    {
        try { CreateLinks(dir, targets); }
        catch (Exception e) when (e is UnauthorizedAccessException || (e is IOException && (e.HResult & 65535) == 1314))
        {
            var si = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            si.ArgumentList.Add("--link-folders");
            si.ArgumentList.Add(v);
            foreach (string target in targets)
            {
                var current = new DirectoryInfo(Path.Combine(dir, Path.GetFileName(target))).LinkTarget;
                if (current == null) si.ArgumentList.Add(target);
                else Check(Same(current, target), "目录目标已变化。");
            }
            Check(si.ArgumentList.Sum(a => a.Length + 4) < 30000, "目录过多，请用 --choose 选择需要的目录。");
            using var helper = Process.Start(si)!;
            helper.WaitForExit();
            Check(helper.ExitCode == 0, "创建链接失败，请检查权限和路径。");
        }
        foreach (var target in targets)
        {
            var link = new DirectoryInfo(Path.Combine(dir, Path.GetFileName(target)));
            Check(Same(link.LinkTarget ?? "", target) && link.Exists, "目录链接验证失败：" + link.Name);
        }
        Log("mapped " + targets.Length);
    }

    static void Recover(string dir, string journal, bool legacy = false)
    {
        if (!File.Exists(journal)) return;
        string raw = File.ReadAllText(journal);
        string[] targets = legacy ? new[]{raw} : JsonSerializer.Deserialize<string[]>(raw) ?? throw new InvalidDataException();
        CheckTargets(dir, targets);
        if (legacy) Check(Same(Path.GetFileName(raw), "data"), "旧记录异常。");
        var conflicts = new List<string>();
        foreach (string target in targets)
        {
            var item = new DirectoryInfo(Path.Combine(dir, Path.GetFileName(target)));
            if (item.LinkTarget == null && !item.Exists && !File.Exists(item.FullName)) continue;
            if (!Same(item.LinkTarget ?? "", target)) { conflicts.Add(item.Name); continue; }
            Directory.Delete(item.FullName, false);
        }
        Check(conflicts.Count == 0, "目录已变化，保留现场：" + string.Join(", ", conflicts));
        File.Delete(journal);
        Log("cleaned " + targets.Length);
    }
}
