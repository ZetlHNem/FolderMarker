using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FolderMarker.WinUI3.Services;

// 图标缓存层：内容签名、纯色<->内容预览双向切换、缓存 ico 清理与降级。
// 从 FolderMarker.cs 拆出来 —— 这些函数只依赖同 class 的其它静态成员。

internal static partial class Program
{

    // Finder 只区分空/非空，文档和子目录也算内容；不解码媒体、不递归子目录。
    private static bool HasMacFolderContent(string folder)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(Io(folder)))
        {
            string name = Path.GetFileName(entry);
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("ehthumbs.db", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".fm_tmp", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".fm_write_tmp", StringComparison.OrdinalIgnoreCase)) continue;
            return true;
        }
        return false;
    }

    private static bool HasThumbnailContent(string folder) => FolderIconStyle switch
    {
        FolderIconStylePolicy.Win10 => FindFolderPreviewEntries(folder).Count > 0,
        FolderIconStylePolicy.MacOS => HasMacFolderContent(folder),
        _ => FindFirstMediaFile(folder) != null
    };

    private static string MacContentSignature(bool hasContents) =>
        ContentSignaturePrefix(FolderIconStylePolicy.MacOS) + (hasContents ? "1" : "0");

    /// <summary>
    /// 内容签名：第一个图片/视频文件的 名字+大小+修改时间，再加文件夹自身修改时间。
    /// 增删文件会改文件夹 mtime，改封面内容会改文件 mtime —— 两种变化都能抓到。
    /// 格式：v2\t文件夹mtime\t媒体文件名\t大小\t媒体mtime
    /// </summary>
    private static string ContentSignature(string folder)
	{
		return ComputeSignature(folder, null);
	}

	private static string ComputeSignature(string folder, string cached)
	{
		int style = FolderIconStyle;
		long folderTicks;
		try
		{
			// 枚举失败不是空目录。返回无效签名让巡检稍后重试，不要误降级。
			if (style == FolderIconStylePolicy.MacOS)
				return MacContentSignature(HasMacFolderContent(folder));
			DirectoryInfo directory = new DirectoryInfo(Plain(folder));
			if (!directory.Exists) return "";
			folderTicks = directory.LastWriteTimeUtc.Ticks;
		}
		catch { return ""; }

		string prefix = ContentSignaturePrefix(style);
		if (style == FolderIconStylePolicy.Win10)
			return ComputeWin10Signature(folder, cached, prefix, folderTicks);

		string cachedName = "";
		long cachedSize = 0;
		long cachedTicks = 0;
		if (!string.IsNullOrEmpty(cached) && cached.StartsWith(prefix, StringComparison.Ordinal))
		{
			string[] parts = cached.Split('\t');
			if (parts.Length >= 5 && long.TryParse(parts[1], out long oldFolderTicks)
				&& oldFolderTicks == folderTicks)
			{
				cachedName = parts[2];
				long.TryParse(parts[3], out cachedSize);
				long.TryParse(parts[4], out cachedTicks);
				if (cachedName.Length == 0) return cached;
				try
				{
					FileInfo file = new FileInfo(Path.Combine(Plain(folder), cachedName));
					if (file.Exists && file.Length == cachedSize && file.LastWriteTimeUtc.Ticks == cachedTicks)
						return cached;
				}
				catch { }
			}
		}

		try
		{
			var signature = new StringBuilder();
			signature.Append(prefix).Append(folderTicks).Append('\t');
			string media = FindFirstMediaFile(folder);
			if (media != null)
			{
				FileInfo file = new FileInfo(Plain(media));
				signature.Append(Path.GetFileName(Plain(media))).Append('\t')
					.Append(file.Exists ? file.Length : 0).Append('\t')
					.Append(file.Exists ? file.LastWriteTimeUtc.Ticks : 0);
			}
			return signature.ToString();
		}
		catch { return ""; }
	}

	private static string ComputeWin10Signature(string folder, string cached, string prefix, long folderTicks)
	{
		if (TryReuseWin10Signature(folder, cached, prefix, folderTicks)) return cached;
		try
		{
			var records = new List<string>();
			foreach (string path in FindFolderPreviewEntries(folder))
			{
				string plainPath = Plain(path);
				string name = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFileName(plainPath)));
				if (Directory.Exists(Io(path)))
				{
					DirectoryInfo directory = new DirectoryInfo(plainPath);
					if (directory.Exists) records.Add("D\t" + name + "\t0\t" + directory.LastWriteTimeUtc.Ticks);
				}
				else
				{
					FileInfo file = new FileInfo(plainPath);
					if (file.Exists) records.Add("F\t" + name + "\t" + file.Length + "\t" + file.LastWriteTimeUtc.Ticks);
				}
			}
			var signature = new StringBuilder();
			signature.Append(prefix).Append(folderTicks).Append('\t').Append(records.Count);
			foreach (string record in records) signature.Append('\t').Append(record);
			return signature.ToString();
		}
		catch { return ""; }
	}

	private static bool TryReuseWin10Signature(string folder, string cached, string prefix, long folderTicks)
	{
		if (string.IsNullOrEmpty(cached) || !cached.StartsWith(prefix, StringComparison.Ordinal)) return false;
		try
		{
			string[] parts = cached.Split('\t');
			if (parts.Length < 4 || !long.TryParse(parts[2], out long oldFolderTicks) || oldFolderTicks != folderTicks
				|| !int.TryParse(parts[3], out int count) || count < 0 || count > 3 || parts.Length != 4 + count * 4)
				return false;

			for (int i = 0; i < count; i++)
			{
				int offset = 4 + i * 4;
				string kind = parts[offset];
				string name = Encoding.UTF8.GetString(Convert.FromBase64String(parts[offset + 1]));
				if (!long.TryParse(parts[offset + 2], out long size)
					|| !long.TryParse(parts[offset + 3], out long writeTicks)) return false;
				string path = Path.Combine(Plain(folder), name);
				if (kind == "D")
				{
					DirectoryInfo directory = new DirectoryInfo(path);
					if (!directory.Exists || directory.LastWriteTimeUtc.Ticks != writeTicks) return false;
				}
				else if (kind == "F")
				{
					FileInfo file = new FileInfo(path);
					if (!file.Exists || file.Length != size || file.LastWriteTimeUtc.Ticks != writeTicks) return false;
				}
				else return false;
			}
			return true;
		}
		catch { return false; }
	}
    private static string ContentSignaturePrefix(int style)
    {
        return style == FolderIconStylePolicy.Default ? "v2\t"
            : "v4\t" + FolderIconStylePolicy.CacheStamp(style) + "\t";
    }

    private static string SigPath(string icoPath)
    {
        return icoPath + ".sig";
    }

    private static void WriteCacheSig(string icoPath, string sig)
    {
        try { File.WriteAllText(Io(SigPath(icoPath)), sig ?? "", Encoding.UTF8); }
        catch { }
    }

    private static string ReadCacheSig(string icoPath)
    {
        try { return File.ReadAllText(Io(SigPath(icoPath)), Encoding.UTF8); }
        catch { return null; }
    }

    // ---------------- 纯色 <-> 内容预览 的双向切换 ----------------

    /// <summary>纯色图标的 IconResource 值（用环境变量，两台电脑各自解析到本机安装目录）</summary>
    private static string PlainIconValue(string color)
    {
        return "%LOCALAPPDATA%\\FolderMarker\\icons\\" + color + ".ico,0";
    }

    private static string CacheIconValue(string iconName)
    {
        return "%LOCALAPPDATA%\\FolderMarker\\cache\\" + iconName + ",0";
    }

    /// <summary>只改 IconResource 这一行，用户自己放在 ini 里的其它键原样保留</summary>
    private static bool SetIconValue(string iniPath, string value, bool refreshIndex = false)
    {
        try
        {
            using (PathLock(iniPath)) { return SetIconValueLocked(iniPath, value, refreshIndex); }
        }
        catch (IOException ex) { TryLog(ex); return false; }
    }

    private static bool SetIconValueLocked(string iniPath, string value, bool refreshIndex)
    {
        if (File.Exists(iniPath + ".fm_tmp")) { return false; }
        string dir = Path.GetDirectoryName(iniPath);
        DateTime write = DateTime.MinValue;
        DateTime access = DateTime.MinValue;

        // 写 desktop.ini 会把这层文件夹的修改时间刷成现在，用户看属性会以为被动过。
        // 记下来，写完还原（和标记时的处理一致）。
        try
        {
            write = Directory.GetLastWriteTimeUtc(dir);
            access = Directory.GetLastAccessTimeUtc(dir);
        }
        catch { }

        try
        {
            List<string> rawIni;
            if (File.Exists(iniPath))
            {
                // An unreadable INI is not an empty INI.  Treating it as
                // empty would discard user keys and could make the cache look
                // safe to delete after a failed update.
                if (!TryReadIni(iniPath, out rawIni))
                {
                    return false;
                }
            }
            else
            {
                rawIni = new List<string>();
            }

            // 纯色和预览互换后继续沿用轮换序号，不退回旧的 ,0 列表缓存。
            if (refreshIndex)
            {
                string old = ReadIconResourceLines(rawIni);
                if (!TryParseMarker(old, out _, out string color, out _) || CustomIconImage.IsToken(color)
                    || !TryParseMarker(value, out _, out string target, out _) || color != target) return false;
                value = IndexedIcon(IconReferencePath(value), NextStyleIconIndex(old, FolderIconStyle));
            }
            List<string> lines = SetIconResource(StripMarkKeys(rawIni), value);
            if (!WriteIni(iniPath, lines))
            {
                return false;
            }
            try { File.SetAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System); }
            catch { }

            if (access != DateTime.MinValue)
            {
                try { Directory.SetLastAccessTimeUtc(dir, access); }
                catch { }
            }

            if (write != DateTime.MinValue)
            {
                try { Directory.SetLastWriteTimeUtc(dir, write); }
                catch { }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static long FolderTicks(string folder)
    {
        try
        {
            DirectoryInfo di = new DirectoryInfo(Plain(folder));
            return di.Exists ? di.LastWriteTimeUtc.Ticks : 0;
        }
        catch { return 0; }
    }

    /// <summary>纯色标记的巡检状态：第一行是上次看到的文件夹 mtime，第二行是上次合成失败的签名</summary>
    private static string PlainStatePath(string folder, string color)
    {
        return Path.Combine(CacheIconDir(), PathHash(folder) + "-" + color + ".lm");
    }

    private static string[] ReadPlainState(string path)
    {
        try
        {
            if (!File.Exists(Io(path))) { return null; }
            return File.ReadAllLines(Io(path), Encoding.UTF8);
        }
        catch { return null; }
    }

    private static void WritePlainState(string path, long ticks, string sig)
    {
        try
        {
            Directory.CreateDirectory(CacheIconDir());
            File.WriteAllText(Io(path), ticks.ToString() + "\r\n" + (sig ?? "") + "\r\n" + FolderMarker.WinUI3.Services.FolderIconStylePolicy.CacheStamp(FolderIconStyle), new UTF8Encoding(false));
        }
        catch { }
    }

    /// <summary>删掉缓存里属于这个文件夹的所有 ico / 签名 / 状态文件（不动被标记文件夹本身）</summary>
    private static void DeleteCacheIcons(string folder)
    {
        try
        {
            string cache = Io(CacheIconDir());
            if (!Directory.Exists(cache)) { return; }

            foreach (string f in Directory.GetFiles(cache, PathHash(folder) + "-*"))
            {
                try { File.Delete(f); }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// 缓存图标降级成纯色图标。
    /// 场景：文件夹里的图片/视频被删光了，或者换了台没有解码器的电脑 —— 不降级的话
    /// 图标会一直挂着那张已经不存在的旧照片，而且每轮巡检都白试一次。
    /// </summary>
    private static bool DowngradeToPlain(string folder, string iniPath, string color)
    {
        try
        {
            using (PathLock(iniPath)) { return DowngradeToPlainLocked(folder, iniPath, color); }
        }
        catch (IOException ex) { TryLog(ex); return false; }
    }

    private static bool DowngradeToPlainLocked(string folder, string iniPath, string color)
    {
        bool custom = IsCustomToken(color);
        if (!custom && !EnsureFolderStyleIcon(color)) return false;
        // 自定义色的纯色 ico 也在 cache（<hash>-c<hex>.ico），ini 继续指它；
        // 不能走 DeleteCacheIcons（会把自己删掉），重建纯色版本并补签名即可。
        if (!SetIconValue(iniPath, custom
                ? CacheIconValue(CacheIconName(folder, color))
                : PlainIconValue(color), refreshIndex: true))
        {
            return false;
        }

        if (!custom)
        {
            DeleteCacheIcons(folder);           // 连同 .sig / .lm 一起清掉
        }
        else
        {
            try
            {
                int ci; double hue, sat;
                ResolveColor(color, out ci, out hue, out sat);
                string p = Path.Combine(CacheIconDir(), CacheIconName(folder, color));
                BuildPlainCustomIco(p, hue, sat);
            }
            catch { }
        }
        NotifyFolder(folder);
        NudgeWriteTime(folder, 1 + ValidColorIndex(color));

        // 签名必须在挪完时间之后写。写早了记录的是旧 mtime，下一轮必然判定
        // 「内容变了」→ 又降级、又挪时间，mtime 每轮 +2~4 秒，一天能跑进未来几十分钟。
        if (custom)
        {
            try
            {
                string p = Path.Combine(CacheIconDir(), CacheIconName(folder, color));
                WriteCacheSig(p, ContentSignature(folder));
            }
            catch { }
        }
        DebugLog("refresh downgrade: 没有可用的内容缩略图，改回纯色 " + color + " " + folder);
        return true;
    }

    /// <summary>颜色在 ValidColors 里的序号，没有就返回 0（给 mtime 偏移用）</summary>
    private static int ValidColorIndex(string color)
    {
        int i = Array.IndexOf(ValidColors, color);
        return i < 0 ? 0 : i;
    }

    /// <summary>
    /// 纯色标记发现文件夹里出现了图片/视频 → 升级成带内容预览的图标。
    /// 只在「文件夹 mtime 变了」时才去枚举文件，平时一轮巡检只有一次 stat 的开销。
    /// 合成失败会记住这次的签名，同样内容不会反复重试。
    /// </summary>
    private static bool TryUpgradePlain(string folder, string iniPath, string color,
        bool force, out string liveIcon)
    {
        liveIcon = color + ".ico";

        long ticks = FolderTicks(folder);
        if (ticks == 0)
        {
            return false;   // 文件夹当前不可访问
        }

        string statePath = PlainStatePath(folder, color);
        string[] state = ReadPlainState(statePath);

        if (!force && state != null && state.Length > 0 &&
            string.Equals(state[0].Trim(), ticks.ToString(), StringComparison.Ordinal))
        {
            return false;   // 文件夹没动过，不可能突然出现媒体文件
        }

        if (!HasThumbnailContent(folder))
        {
            WritePlainState(statePath, ticks, "");
            return false;
        }

        // Finder 的小帧也会随第一份内容出现纸边。仅写 INI 并通知目录不足以
        // 让已打开的视图立即重读，和最后一份内容删除时共用 Shell 提交流程。
        if (FolderIconStyle == FolderIconStylePolicy.MacOS)
            return RefreshStyleMark(folder, iniPath, FolderIconStylePolicy.MacOS, default, out liveIcon);

        string sig = ContentSignature(folder);

        if (!force && state != null && state.Length > 1 &&
            string.Equals(state[1].Trim(), sig, StringComparison.Ordinal))
        {
            WritePlainState(statePath, ticks, sig);   // 这个内容上次就没合成出来，别反复试
            return false;
        }

        string name = CacheIconName(folder, color);
        string ico = Path.Combine(CacheIconDir(), name);

        if (TryBuildThumbnailIcon(folder, color, ico) == null)
        {
            WritePlainState(statePath, ticks, sig);
            DebugLog("refresh skip: 纯色升级失败（无可用缩略图） " + folder);
            return false;
        }

        if (!SetIconValue(iniPath, CacheIconValue(name), refreshIndex: true))
        {
            return false;
        }

        // 换成新图标之后同样要让「文件夹缩略图缓存」失效，否则窗口里还是旧样子。
        // 顺序：先通知（触发重绘），再挪时间（作废缓存）。
        NotifyFolder(folder);
        NudgeWriteTime(folder, 1 + ValidColorIndex(color));
        WriteCacheSig(ico, ContentSignature(folder));

        try { File.Delete(Io(statePath)); }
        catch { }

        liveIcon = name;
        DebugLog("refresh upgrade: 纯色 -> 内容预览 " + name);
        return true;
    }
}
