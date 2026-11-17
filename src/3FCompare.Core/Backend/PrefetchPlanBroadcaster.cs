using System.Runtime.InteropServices;
using _3FCompare.Core.Backend.Interop;
using _3FCompare.Core.Diagnostics;

namespace _3FCompare.Core.Backend;

/// <summary>进程级预取计划下发器。
/// 复刻 VB <c>前后预取控制器</c>（3fp/kernel/FFF.Player/Core/前后预取控制器.vb）的语义：
/// 打开媒体成功后，把"当前媒体 + 同目录邻居"按 图片 ±3 / 视频 ±1 的远近顺序拼成
/// '\n'-分隔 UTF-8 串推给内核 PrefetchService；退到最后一路媒体关闭时推空计划取消工作。
/// 纯事件驱动，不另起线程/定时器；内核侧 helper 与 worker 线程由 PrefetchService 自理。
/// 任何失败（缺导出 / InvalidArgument / 异常）都在本类内吞掉并闩死，绝不冒泡到播放路径或 UI。</summary>
internal static class PrefetchPlanBroadcaster
{
    private const uint PlanVersion = 1;        // FFF3FP_PREFETCH_PLAN_VERSION
    private const uint FlagStillBrowsing = 1;  // FFF3FP_PREFETCH_FLAG_STILL_BROWSING
    private const uint FlagPlaying = 2;        // FFF3FP_PREFETCH_FLAG_PLAYING

    // ---- 布局自检（运行期）----
    // plan = 4×u32 头(16) + 指针(IntPtr.Size) + 4×u32 reserved(16) = 32 + IntPtr.Size。
    //   x64 = 40 字节；x86 = 36 字节。与 FFF.Player.Prefetch.h:20 逐字段对照见交付对照表。
    // status = 8×u32 头(32) + 6×u64 计数(48) + 8×u32 reserved(32) = 112 字节，与指针宽度无关。
    static PrefetchPlanBroadcaster()
    {
        // 布局自检：plan = 4×u32 头(16) + 指针(IntPtr.Size) + 4×u32 reserved(16) = 32 + IntPtr.Size。
        //   x64 = 40 字节；x86 = 36 字节。与 FFF.Player.Prefetch.h:20 逐字段对照见交付对照表。
        // status = 8×u32 头(32) + 6×u64 计数(48) + 8×u32 reserved(32) = 112 字节，与指针宽度无关。
        int planSize = Marshal.SizeOf<Fff3FpPrefetchPlan>();
        if (planSize != 32 + IntPtr.Size)
            throw new InvalidOperationException(
                $"Fff3FpPrefetchPlan 布局漂移：{planSize} != {32 + IntPtr.Size}（应与 FFF.Player.Prefetch.h:20 一致）");
        int statusSize = Marshal.SizeOf<Fff3FpPrefetchStatus>();
        if (statusSize != 112)
            throw new InvalidOperationException(
                $"Fff3FpPrefetchStatus 布局漂移：{statusSize} != 112（应与 FFF.Player.Prefetch.h:38 一致）");

        // VB Shared New 里的 UnionWith：RAW 同时并入媒体白名单与图片集合。
        foreach (string ext in RawExts)
        {
            MediaExts.Add(ext);
            ImageExts.Add(ext);
        }
    }

    // ---- 扩展名清单（逐字照抄 VB 播放列表.vb / Raw格式.vb，不改判据）----

    // 相机 RAW（VB Raw格式.扩展名）。邻居一律跳过（LibRaw 整帧解码会同时压 3~6 张高像素图）；
    // 当前项本身仍可作为首项推下去。.x3f 在 VB 里按 libraw 能力位条件剔除，这里为简化始终列入，
    // 最坏后果是内核 worker 打不开某个邻居文件——它自己会跳过，不影响播放。
    private static readonly HashSet<string> RawExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".cr2", ".cr3", ".crw",
        ".nef", ".nrw", ".arw", ".srf", ".sr2",
        ".raf", ".orf", ".rw2", ".rwl",
        ".pef", ".srw", ".3fr", ".fff", ".iiq", ".mos",
        ".mrw", ".x3f", ".gpr", ".erf",
        ".kdc", ".k25", ".dcr", ".raw", ".rwz", ".mef",
    };

    // VB 播放列表.媒体扩展名（含 RAW 并集）——同目录邻居白名单。
    private static readonly HashSet<string> MediaExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".webm", ".flv", ".ts", ".m2ts", ".mts",
        ".mpg", ".mpeg", ".vob", ".ogv", ".3gp", ".3g2", ".rm", ".rmvb", ".asf", ".divx",
        ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".ape", ".ac3", ".eac3", ".dts", ".mka",
        ".wv", ".tak", ".aif", ".aiff", ".amr", ".au", ".ra", ".tta", ".mpc",
        ".png", ".jpg", ".jpeg", ".jpe", ".gif", ".apng", ".webp", ".jxl", ".bmp", ".tif", ".tiff",
        ".ico", ".avif", ".avifs", ".heic", ".heif", ".jxr", ".wdp", ".hdp",
    };

    // VB 播放列表.图片扩展名（含 RAW 并集）——判定当前项走 ±3 静态浏览档。
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".gif", ".apng", ".webp", ".jxl", ".bmp", ".tif", ".tiff",
        ".ico", ".avif", ".avifs", ".heic", ".heif", ".jxr", ".wdp", ".hdp",
    };

    // VB 前后预取控制器.排除扩展名：裸 YUV/RGB 整帧邻居不适合预取。
    private static readonly HashSet<string> ExcludedNeighborExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".yuv", ".rgb",
    };

    private static readonly Lock _gate = new();
    // 本进程活着的媒体路数。退到 0 才推空计划：3FCompare 是多路对比窗，
    // 关掉其中一路不该把另一路仍在看的邻居计划一起清掉。
    private static int _activeSessions;
    private static uint _generation;
    private static string? _lastSignature;
    // 1 = 缺导出 或 曾收 InvalidArgument：结构性问题重试不会自愈，本进程剩余时间不再推。
    private static int _unavailable;

    /// <summary>一路媒体打开成功后调用。线程安全；内部完成同目录邻居枚举、签名去重与下发。</summary>
    public static void OnMediaOpened(string path)
    {
        if (_unavailable != 0 || string.IsNullOrWhiteSpace(path)) return;
        try
        {
            lock (_gate)
            {
                _activeSessions++;
                if (_unavailable != 0) { _activeSessions--; return; }
                var (paths, flags, signature) = BuildPlanLocked(path);
                if (string.Equals(signature, _lastSignature, StringComparison.Ordinal)) return;
                uint gen = ++_generation;
                if (!TrySendLocked(paths, gen, flags))
                {
                    // 发送失败（含已闩死）：撤销签名，下次打开重试一次。
                    _lastSignature = null;
                    return;
                }
                _lastSignature = signature;
                if (_unavailable == 0)
                    AppLog.Info("Prefetch",
                        $"下发计划 gen={gen} flags={flags} paths={paths.Count} ({Path.GetFileName(path)})");
            }
        }
        catch (Exception ex)
        {
            // 预加载不能影响播放：任何路径上的异常都留一行日志后吞掉。
            AppLog.Warn("Prefetch", $"OnMediaOpened 兜底: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>一路媒体关闭/会话释放后调用。退到最后一路时推空计划取消内核工作。</summary>
    public static void OnMediaClosed()
    {
        if (_unavailable != 0) return;
        try
        {
            lock (_gate)
            {
                if (_activeSessions > 0) _activeSessions--;
                if (_activeSessions > 0) return; // 还有别的路在播，保留其计划
                _activeSessions = 0;
                const string emptySig = "<empty>";
                if (string.Equals(emptySig, _lastSignature, StringComparison.Ordinal)) return;
                uint gen = ++_generation;
                if (!TrySendLocked([], gen, 0))
                {
                    _lastSignature = null;
                    return;
                }
                _lastSignature = emptySig;
                AppLog.Info("Prefetch", $"清空计划 gen={gen}（最后一路媒体关闭）");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Prefetch", $"OnMediaClosed 兜底: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>构造"当前 + 邻居"路径表与标志。调用方必须已持 <see cref="_gate"/>。</summary>
    private static (List<string> paths, uint flags, string signature) BuildPlanLocked(string currentPath)
    {
        string fullCurrent;
        try { fullCurrent = Path.GetFullPath(currentPath); }
        catch
        {
            return ([currentPath], FlagPlaying, "err:" + currentPath);
        }

        var siblings = new List<string>();
        string? dir = Path.GetDirectoryName(fullCurrent);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    if (MediaExts.Contains(Path.GetExtension(f))) siblings.Add(f);
                }
            }
            catch
            {
                siblings.Clear();
            }
        }
        // VB 用自然文件名比较器（"1,2,10" 而非 "1,10,2"）；C# 无内置自然排序，
        // 这里退为 OrdinalIgnoreCase 文件名序、全路径兜底。只影响选中哪些邻居做预热，不影响接线正确性。
        siblings.Sort(CompareByName);

        int idx = siblings.FindIndex(p => string.Equals(p, fullCurrent, StringComparison.OrdinalIgnoreCase));
        bool isImage = ImageExts.Contains(Path.GetExtension(fullCurrent));
        // VB：图片 {1,-1,2,-2,3,-3}（±3），视频 {1,-1}（±1）。
        int[] offsets = isImage ? [1, -1, 2, -2, 3, -3] : [1, -1];
        uint flags = isImage ? FlagStillBrowsing : FlagPlaying;

        var plan = new List<string> { fullCurrent };
        foreach (int off in offsets)
        {
            int j = idx < 0 ? -1 : idx + off;
            if (j < 0 || j >= siblings.Count) continue;
            string neighbor = siblings[j];
            if (RawExts.Contains(Path.GetExtension(neighbor))) continue;       // RAW 邻居不预取
            if (ExcludedNeighborExts.Contains(Path.GetExtension(neighbor))) continue; // .yuv/.rgb 不预取
            plan.Add(neighbor);
        }

        // 与 VB 同口径的签名去重：flags + '\n' 分隔路径，逐字相同则不重发。
        string signature = flags + "|" + string.Join("\n", plan);
        return (plan, flags, signature);
    }

    private static int CompareByName(string a, string b)
    {
        int c = string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>实际下发。调用方必须已持 <see cref="_gate"/>。失败/缺导出/InvalidArgument 都在此闩死。</summary>
    private static bool TrySendLocked(List<string> paths, uint generation, uint flags)
    {
        nint ptr = nint.Zero;
        try
        {
            if (paths.Count > 0)
                ptr = Marshal.StringToCoTaskMemUTF8(string.Join("\n", paths));
            var plan = new Fff3FpPrefetchPlan
            {
                Size = (uint)Marshal.SizeOf<Fff3FpPrefetchPlan>(),
                Version = PlanVersion,
                Generation = generation,
                Flags = flags,
                PathsUtf8 = ptr,
            };

            FffResult rc;
            try
            {
                rc = Fff3FpNative.FFF3FP_SetPrefetchPlan(in plan);
            }
            catch (EntryPointNotFoundException)
            {
                // 旧盘 DLL 没有这个追加导出：与 VB"支持前后预取=False"同口径，整进程静默禁用。
                Interlocked.Exchange(ref _unavailable, 1);
                AppLog.Info("Prefetch", "FFF3FP_SetPrefetchPlan 导出不存在，预取静默禁用（旧内核）");
                return false;
            }

            if (rc == FffResult.InvalidArgument)
            {
                // size/version 错配是结构性问题，重试不会自愈：本进程剩余时间不再推，也不抛给 UI。
                Interlocked.Exchange(ref _unavailable, 1);
                AppLog.Warn("Prefetch",
                    $"SetPrefetchPlan 返回 InvalidArgument(gen={generation})，本进程禁用预取推送");
                return false;
            }
            return rc == FffResult.Success;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Prefetch", $"SetPrefetchPlan 异常: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        finally
        {
            if (ptr != nint.Zero) Marshal.FreeCoTaskMem(ptr);
        }
    }
}
