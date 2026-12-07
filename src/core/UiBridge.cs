// 3.0 的 UI 层（WinUI 3）不直接引用核心引擎的私有方法，但又需要几个「按路径清缓存」的能力。
// 这里用 partial Program 开一层 internal 门面，只暴露必要动作，避免把整片私有实现改成 public。
internal static partial class Program
{
    /// <summary>从 marked.txt 移除一条记录（引擎同款加锁实现）。</summary>
    internal static void UiRemoveMarked(string folder)
    {
        RemoveMarked(folder);
    }

    /// <summary>删掉某个文件夹对应的缓存 ico / .sig / .lm（不含纯色 ico）。</summary>
    internal static void UiDeleteCacheIcons(string folder)
    {
        DeleteCacheIcons(folder);
    }

    /// <summary>把 \\?\ 前缀去掉，给资源管理器/界面显示用。</summary>
    internal static string UiPlain(string path)
    {
        return Plain(path);
    }
}
