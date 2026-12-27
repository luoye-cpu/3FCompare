using System.Globalization;
using System.Text;

namespace _3FCompare.Localization;

/// <summary>双语语言管理器。
/// 提供 <see cref="T"/> 资源查找与 <see cref="LanguageChanged"/> 语言切换通知；
/// 主窗体及各控件订阅该事件以在运行时刷新文本。
/// <para><b>维护约定</b>：<see cref="Chinese"/> 与 <see cref="English"/> 必须<b>键集合完全一致</b>。
/// <c>T()</c> 只查当前语言表，缺键会原样返回 key（用户看到 <c>Status_ColorModeUnified</c> 这类裸键名），
/// 且不会有任何报错 —— 新增键时请<b>两张表同时加</b>；可用 <see cref="FindMissingKeys"/> 自检。</para></summary>
public static class LanguageManager
{
    private static int _currentLanguage = 0; // 0=中文, 1=英文

    /// <summary>语言变更通知（切换语言后触发，监听者据此刷新自身文本）。</summary>
    public static event EventHandler? LanguageChanged;

    public static int CurrentLanguage
    {
        get => _currentLanguage;
        set => SetLanguage(value);
    }

    public static bool IsEnglish => _currentLanguage == 1;

    public static void SetLanguage(int lang)
    {
        if ((lang is 0 or 1) && _currentLanguage != lang)
        {
            _currentLanguage = lang;
            RaiseWeakSubscriptions();
            LanguageChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>以<b>弱引用</b>方式订阅语言切换事件（AOT 安全：不使用反射）。
    /// <para><b>为什么需要</b>：<c>LanguageChanged</c> 是静态事件，若用
    /// <c>LanguageChanged += (_, _) =&gt; this.Refresh()</c> 这类捕获 <c>this</c> 的 lambda 订阅，
    /// 静态事件会永久持有该实例——窗口关闭、控件从视觉树移除后仍不会被回收，
    /// 连带其持有的引擎会话 / D3D 设备 / 原生线程一起泄漏（P1-2）。</para>
    /// <para><b>用法</b>：<c>LanguageManager.SubscribeWeak(this, c =&gt; c.OnLanguageChanged());</c>
    /// 注意 handler 必须通过<b>参数</b>访问目标，<b>不要</b>捕获 <c>this</c>，
    /// 否则会重新形成强引用、使弱订阅失去意义。</para></summary>
    private static readonly List<WeakSubscription> _weakSubs = new();

    public static IDisposable SubscribeWeak<T>(T target, Action<T> handler) where T : class
    {
        ArgumentNullException.ThrowIfNull(target);
        var sub = new WeakSubscription(target, o => handler((T)o));
        lock (_weakSubs)
        {
            _weakSubs.Add(sub);
            // 顺带剪除已失效条目：订阅点会随窗口/控件反复创建，而语言切换并不频繁
            // ——只在订阅与触发两个时机清理，成本可忽略。
            _weakSubs.RemoveAll(s => !s.IsAlive);
        }
        return sub;
    }

    /// <summary>触发全部弱订阅，并剪除目标已被回收的条目。
    /// <para><b>为什么必须主动剪除</b>：弱引用只保证「不阻止目标被回收」，
    /// 并不保证「订阅会自动从列表里消失」。目标死后委托与其闭包仍驻留在列表里，
    /// 窗口反复开关会持续累积 —— 这与「自动失效」并不等价，长期运行是实打实的泄漏。</para></summary>
    private static void RaiseWeakSubscriptions()
    {
        WeakSubscription[] snapshot;
        lock (_weakSubs)
        {
            snapshot = _weakSubs.ToArray();
            _weakSubs.RemoveAll(s => !s.IsAlive);
        }
        // 锁外回调：handler 可能反过来订阅/退订，避免自死锁
        foreach (var s in snapshot) s.TryInvoke();
    }

    /// <summary>单条弱订阅：目标存活时回调，被回收后由 <see cref="RaiseWeakSubscriptions"/> 剪除。</summary>
    private sealed class WeakSubscription : IDisposable
    {
        private readonly WeakReference<object> _weak;
        private readonly Action<object> _handler;
        private bool _disposed;

        public WeakSubscription(object target, Action<object> handler)
        {
            _weak = new WeakReference<object>(target);
            _handler = handler;
        }

        /// <summary>目标是否仍存活（已退订的视为不存活）。</summary>
        public bool IsAlive => !_disposed && _weak.TryGetTarget(out _);

        public void TryInvoke()
        {
            if (_disposed) return;
            if (_weak.TryGetTarget(out var alive)) _handler(alive);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_weakSubs) { _weakSubs.Remove(this); }
        }
    }

    // 中文文本
    private static readonly Dictionary<string, string> Chinese = new()
    {
        // 窗口标题
        ["Settings_DialogTitle"] = "设置",
        // 硬件加速
        ["Hardware_EnableHardwareDecode"] = "启用硬件解码 (GPU)",
        ["Hardware_DecodeGPU"] = "解码 GPU：",
        ["Hardware_GpuHint"] = "当前版本暂不支持指定 GPU（固定使用系统默认）",

        // 步进
        ["Stepping_StepByFrame"] = "按帧步进步长：",
        ["Stepping_StepBySecond"] = "按秒步进步长：",

        // 窗口
        ["Window_StartFullscreen"] = "启动时进入全屏模式",
        ["Window_HideChrome"] = "全屏时隐藏时间轴/工具栏",

        // 色彩
        ["Color_Auto"] = "自动",
        ["Color_Auto_Long"] = "自动 (按显示器能力)",
        ["Color_SDR"] = "SDR 输出",
        ["Color_HDRAuto"] = "HDR 输出 (自动检测)",

        // 布局
        ["Layout_DefaultCols"] = "默认网格列数：",
        ["Layout_DefaultRows"] = "默认网格行数：",

        // FFmpeg
        ["FFmpeg_Path"] = "FFmpeg DLL 目录：",
        ["FFmpeg_Browse"] = "浏览…",
        ["FFmpeg_Hint"] = "优先级：手动设置 > 同目录 DLL > ffmpeg-full/ 子目录",
        ["FFmpeg_Test"] = "测试探测",

        // 设置
        ["Settings_Ok"] = "确定",
        ["Settings_Cancel"] = "取消",

        // 系统提示
        ["Msg_FolderTitle"] = "选择包含 FFmpeg DLL 的目录",
        ["Msg_AutoDetect"] = "留空 = 自动探测（手动设置 > 同目录 > ffmpeg-full/ > PATH）",
        ["Msg_ValidateSuccess"] = "✓ 目录有效",
        ["Msg_ValidateFailed"] = "✗ 目录无效",
        ["Msg_AutoDetectSuccess"] = "✓ 自动检测到：",
        ["Msg_AutoDetectFailed"] = "当前未找到 FFmpeg",
        ["Msg_DemoModeTitle"] = "缺少必需组件",
        ["Msg_DemoModeMissingFfmpeg"] = "未找到 FFmpeg 相关 DLL（avcodec 等），无法启动真实播放引擎。",

        // 缺 FFmpeg 引导弹窗：自定义按钮（MessageBox 无法定制按钮文字，改用 PromptDialog）
        ["Msg_DemoModeClose"] = "关闭",
        ["Msg_DemoModeOpenSettings"] = "打开设置…",
        ["Msg_DemoModeRestartNeeded"] = "FFmpeg 路径设置已保存。\n\n重新启动后才会加载新的 FFmpeg 探测链。\n\n是否立即重新启动？",

        // ---- 窗口 / 状态栏 / 菜单 / 侧边栏（0.1.4 双语完善新增）----
        ["Win_Title"] = "3FCompare – ICAT 类视频盯帧对比",
        ["Menu_File"] = "文件(&F)",
        ["Menu_Open"] = "打开视频…",
        ["Menu_SaveSession"] = "保存会话…",
        ["Menu_LoadSession"] = "加载会话…",
        ["Menu_ExportFrame"] = "导出当前帧 PNG… (Ctrl+S)",
        ["Menu_LoadDynamicMetadata"] = "载入动态元数据…",
        ["Menu_ClearDynamicMetadata"] = "清除注入的动态元数据",
        ["Menu_Exit"] = "退出",
        ["Menu_View"] = "视图(&V)",
        ["Menu_ToggleSingle"] = "单屏/多屏切换",
        ["Menu_Fullscreen"] = "全屏切换 (F11)",
        ["Menu_Probe"] = "像素探针",
        ["Menu_Bookmarks"] = "书签",
        ["Menu_Offset"] = "偏移校准 (F6)",
        ["Menu_MediaInfo"] = "媒体信息",
        ["Menu_Diff"] = "差异叠加",
        ["Menu_Audio"] = "音频",
        ["Menu_Panels"] = "面板",
        ["Menu_GridLayout"] = "网格布局",
        ["Menu_Grid_2x1"] = "2×1（默认）",
        ["Menu_Grid_2x2"] = "2×2",
        ["Menu_Grid_3x3"] = "3×3",
        ["Menu_Grid_Auto"] = "自动",
        // 视图模式两项（菜单顶部一列，互斥单选）：2026-09-30 把「标准网格」与「A/B 可拖动」合成一项。只写身份，不写解释 ——
        // 每种模式具体怎么排布、显示几路，切过去之后由状态栏那句话说明。
        ["Menu_ViewMode"] = "视图模式",
        ["Menu_Mode_Standard"] = "网格对比（分割线可拖）",
        ["Menu_Mode_Wipe"] = "左右拉动对比",
        ["Menu_Mode_LayoutEditor"] = "布局编辑器（自由拼接）…",

        // ── 自由拼接布局编辑器（Views/MosaicLayoutEditorWindow）──
        ["Layout_Title"] = "布局编辑器 — 自由拼接",
        ["Layout_Hint"] = "点选一块，然后竖切或横切。每块可指定显示第几路。双击块 = 竖切，右键 = 横切。",
        ["Layout_SplitV"] = "竖切",
        ["Layout_SplitH"] = "横切",
        ["Layout_Merge"] = "合并（删掉这道线）",
        ["Layout_ThisTileShows"] = "这一块显示：",
        ["Layout_Reset"] = "重置为单块",
        ["Layout_ResetDone"] = "已重置为单块。",
        ["Layout_SelectFirst"] = "先点选一块再操作。",
        ["Layout_SplitNoEffect"] = "切分未生效（块已到最小尺寸下界）。",
        ["Layout_SplitV_Done"] = "已竖切，新块自动分配了下一路。",
        ["Layout_SplitH_Done"] = "已横切，新块自动分配了下一路。",
        ["Layout_MergeSkipped"] = "这一块与相邻块显示的不是同一路，或拼起来不是矩形 ⇒ 未合并。",
        ["Layout_MergeDone"] = "已合并相邻同路块。",
        ["Layout_Empty"] = "布局为空，无法应用。",
        ["Layout_SplitAtClick"] = "已在鼠标位置切开。",
        ["Layout_Confirm"] = "确定",
        ["Layout_Cancel"] = "取消",

        // ── 「选择路」对话框（Views/RoutePickerWindow）──
        ["Menu_Mode_RoutePicker"] = "选择路（指定哪些路参与）…",
        ["Routes_Title"] = "选择路 — 指定哪些路参与拉动对比",
        ["Routes_Hint"] = "每一行是拉动的一条带，选它显示第几路。同一路可以出现在多条带上（重复对照）。",
        ["Routes_BandCount"] = "条带数：",
        ["Routes_ResetIdentity"] = "重置为依次对应",
        ["Pb_AddRoute"] = "加路（选择文件并新开一路）…",
        ["Menu_CompareOptions"] = "对比选项",
        ["Menu_Mode_Swap"] = "左右互换（AB）",
        ["Menu_Mode_Rotate"] = "轮换各格画面",
        ["Menu_AutoCompare"] = "打开后自动进入对比模式",
        ["Menu_Timeline"] = "时间轴 (T)",
        ["Menu_StatusBar"] = "状态栏 (Shift+T)",
        ["Menu_FloatingTransport"] = "浮动传输栏",
        // 侧栏三态（展开 / 图标栏 / 完全隐藏）。快捷键 Ctrl+H 的理由见 MainWindow.OnKeyDown。
        ["Menu_Sidebar"] = "侧栏 (Ctrl+H)",
        ["Menu_Sidebar_Expanded"] = "展开",
        ["Menu_Sidebar_Rail"] = "图标栏",
        ["Menu_Sidebar_Hidden"] = "隐藏",
        ["Menu_Settings"] = "设置(&S)",
        ["Menu_SettingsDialog"] = "设置…",
        ["Menu_Settings_Lang"] = "语言",
        ["Status_EngineReal"] = "引擎: FFF.Native (3FP)",
        ["Status_EngineDemo"] = "引擎: 演示模式 (Simulated)",
        ["Status_ReadyOpen"] = "就绪 — 点击「打开视频」或拖拽文件",
        ["Status_Ready"] = "就绪 — 打开视频开始对比",
        ["Status_DemoHint"] = "演示模式 — 打开任意视频文件体验（画面为合成）",
        ["Status_GridMode"] = "网格",
        ["Status_SingleMode"] = "单屏",
        // 各路帧率不同时，"第 N 帧"在各路指向的是不同时刻的内容
        ["Status_FpsMismatch"] = "各路帧率不一致（按时间对齐）",
        ["Status_DmLoadedAll"] = "已注入动态元数据：{0} 条，作用于 {1}/{2} 路",
        ["Status_DmLoadedPartial"] = "动态元数据只注入了 {1}/{2} 路（其余路被内核拒绝）",
        ["Status_DmLoadedNone"] = "动态元数据注入失败：{1}/{2} 路全部被拒（旧内核不支持，或载荷被校验拒绝）",
        ["Status_DmCleared"] = "已清除注入的动态元数据（{0}/{1} 路）",
        ["Status_DmClearNone"] = "当前没有已注入的动态元数据",
        ["Status_DmNeedMedia"] = "请先打开视频，再载入动态元数据",
        ["Msg_DmLoadFailed"] = "动态元数据文件无法载入。",
        // 外部色彩变换模块的解锁提示（仅当该模块在盘上且未解锁时出现；文案保持中性，不出现厂家名）
        ["Unlock_Title"] = "色彩变换模块未解锁",
        ["Unlock_Body"] = "检测到色彩变换模块，但它尚未解锁。请输入 22 位二级码；旧版 8 位 TOTP 解锁码已失效。取消则本次仍按基础层出画，不会有任何提示。",
        ["Unlock_CodeLabel"] = "二级码（22 位 Base64url）",
        ["Unlock_CodePlaceholder"] = "22 位二级码",
        ["Unlock_Cancel"] = "取消 / Cancel",
        ["Unlock_Confirm"] = "确定 / OK",
        ["Unlock_WrongCode"] = "二级码未被接受（第 {0}/{1} 次）。请重新输入 22 位二级码，或取消以按基础层出画。",
        ["Unlock_NotPersisted"] = "二级码已被接受，但没能写入本机 TPM 保险箱 ⇒ 本次运行有效，重启后需要重新输入。",
        ["Unlock_VaultOnlyNotice"] = "此设备没有可用的 TBS：二级码会保存到本机 TPM，但无法检测 TPM 时钟回滚。",
        ["Status_Color"] = "色彩",
        // 设置窗口「外观」节
        ["Theme_SectionTitle"] = "外观",
        ["Theme_Mode"] = "主题",
        ["Theme_System"] = "跟随系统",
        ["Theme_Light"] = "浅色",
        ["Theme_Dark"] = "深色",
        ["Theme_Hint"] = "改选立即生效；点「确定」后保存，取消则还原。",
        ["Status_ColorModeUnified"] = "色彩：各路 HDR 状态不一致 — 色调映射统一为 HDR",
        ["Align_SectionTitle"] = "分辨率对齐",
        ["Align_Mode"] = "对齐方式",
        ["Align_Relative"] = "相对对齐（各路露出相同相对位置）",
        ["Align_Pixel"] = "像素级对齐（各路露出相同像素尺寸）",
        ["Align_Hint"] = "仅在对比模式的无缝放大下生效。像素级对齐以最小的那一路为基准，" +
                         "高分辨率路会被放得更大（窗口更大 ⇒ 显存占用按平方增长，可能触发预算闸门）。",
        // 注入钩子防护（docs/33 §八）：RTSS/MSI Afterburner 在场 + 多路时的一次性提醒
        ["Status_OverlayHookWarning"] = "检测到 RTSS/MSI Afterburner 钩子，多路播放可能崩溃，建议将 3FCompare.exe 加入 RTSS 排除列表",
        ["Status_ExportDone"] = "已导出截图",
        ["Status_Steps"] = "步进",
        // 状态栏主信息条：用带占位符的格式串，绝不拼接 —— 模式名/路数/步长单位/失败路数
        // 在 zh 与 en 里的语序不同（"4 路失败" vs "4 route(s) failed"），拼接会把中文语序
        // 钉死在英文界面上（#19）。{0}=模式名 {1}=路数，{0}=步进标签 {1}=帧 {2}=秒，{0}=失败路数。
        ["Status_ModeRoutesFmt"] = "{0}模式 | 路数 {1}/9",
        ["Status_StepsFmt"] = " | {0}: {1}帧/{2:0.#}秒",
        ["Status_FailedRoutesFmt"] = " | {0} 路失败",
        ["Sidebar_Title"] = "工具",
        ["Tab_Probe"] = "探针",
        ["Tab_Bookmarks"] = "书签",
        ["Tab_Offset"] = "偏移",
        ["Tab_Media"] = "媒体",
        ["Tab_Audio"] = "音频",
        ["Mag_Magnifier"] = "放大镜",
        ["Tb_Play"] = "播放",
        ["Tb_Pause"] = "暂停",
        ["Tb_FramePrevFmt"] = "后退 {0} 帧",
        ["Tb_FrameNextFmt"] = "前进 {0} 帧",
        ["Tb_SecPrevFmt"] = "后退 {0} 秒",
        ["Tb_SecNextFmt"] = "前进 {0} 秒",
        ["Tb_TipFmt"] = "{0}（快捷键 {1}）",
        ["Tb_Speed"] = "播放速度",
        ["Tb_Add"] = "加路",
        ["Tb_Remove"] = "减路",
        ["Tb_ColorMode"] = "SDR: 标准动态范围输出 | HDR: 高动态范围输出（自动检测显示器能力）",
        // 设置窗口「色彩」节：SDR 源在 HDR（Advanced Color）显示器上的呈现路径。
        // 会话级 —— 改动后新开的会话生效，已开会话不热切换。
        ["SdrScRgb_Mode"] = "SDR 广色域/10bit 呈现",
        ["SdrScRgb_Never"] = "从不（传统 SDR 交换链）",
        ["SdrScRgb_Auto"] = "自动（Advanced Color 显示器上走 scRGB）",
        ["SdrScRgb_Hint"] = "开启后，10bit 或广色域的 SDR 内容在 HDR（Advanced Color）显示器上改用 16bit scRGB 呈现，避免色域被压回 Rec.709 与 gamma 链上的二次处理。显示器未开启 HDR 时自动回退，无影响。",
        ["Probe_Title"] = "像素探针",
        ["Probe_Coord"] = "坐标: --",
        ["Probe_Hint"] = "鼠标悬停视频面以读取像素\n（显示颜色管理前码值）",
        ["Probe_ReadFail"] = "读取失败",
        ["Probe_Bits"] = "码值(8位)",
        ["Bookmark_Title"] = "书签",
        ["Bookmark_NotePlaceholder"] = "备注内容…",
        // 书签/偏移按钮的文案：字形（＋ ⇩ ◎ ◀ ▶ ↺）已改为 Controls/AppIcons.cs 的矢量图标，
        // 消费端（BookmarkPanel / OffsetPanel）用"图标 + 本文案"装配 —— 这里只留纯文本。
        ["Bookmark_Add"] = "添加当前帧",
        ["Bookmark_Export"] = "导出…",
        ["Offset_Title"] = "偏移校准（相对第 1 路）",
        ["Offset_Value"] = "偏移: 0ms (0帧@24fps)",
        ["Offset_ValueFmt"] = "偏移: {0}ms ({1:0.#}帧 @{2})",
        ["Offset_Align"] = "对齐于此帧",
        ["Offset_MsMinus"] = "100ms",
        ["Offset_MsPlus"] = "100ms",
        ["Offset_FrameMinus"] = "1帧",
        ["Offset_FramePlus"] = "1帧",
        ["Offset_Reset"] = "归零",
        ["Offset_NotSelected"] = "未选中路",
        ["MediaInfo_Title"] = "媒体信息",
        ["MediaInfo_Empty"] = "选中一个已打开的媒体以查看信息",
        ["MediaInfo_File"] = "文件",
        ["MediaInfo_Video"] = "— 视频 —",
        ["MediaInfo_Resolution"] = "分辨率",
        ["MediaInfo_Codec"] = "编码",
        ["MediaInfo_Framerate"] = "帧率",
        ["MediaInfo_PixelFormat"] = "像素格式",
        ["MediaInfo_Color"] = "色彩",
        ["MediaInfo_Hdr"] = "HDR",
        ["MediaInfo_DmSource"] = "动态元数据来源",
        ["MediaInfo_DmBitstream"] = "位流（文件自带）",
        ["MediaInfo_DmInjected"] = "注入（外部载入）",
        ["MediaInfo_DmUnsupported"] = "内核不支持此查询",
        ["MediaInfo_Frames"] = "帧数",
        ["MediaInfo_Lossless"] = "无损",
        ["MediaInfo_Interlaced"] = "交错",
        ["MediaInfo_Yes"] = "是",
        ["MediaInfo_No"] = "否",
        ["MediaInfo_Audio"] = "— 音频 —",
        ["MediaInfo_AudioCodec"] = "编码",
        ["MediaInfo_Channels"] = "声道",
        ["MediaInfo_Container"] = "— 容器 —",
        ["MediaInfo_Format"] = "格式",
        ["MediaInfo_Duration"] = "时长",
        ["MediaInfo_Bitrate"] = "码率",
        ["MediaInfo_FileSize"] = "文件大小",
        ["Audio_Title"] = "音频",
        ["Audio_Track"] = "音轨:",
        ["Audio_Volume"] = "音量:",
        ["Audio_Mute"] = "静音",
        ["Audio_Hint"] = "音轨选择对真实 3FP 会话生效；演示模式为占位。",
        ["Timeline_SetA"] = "设为 A 点",
        ["Timeline_SetB"] = "设为 B 点",
        ["Diff_HeaderFmt"] = "差异热力图  [{0}] vs [{1}]  （点击刷新）",
        ["Diff_SampleFail"] = "采样失败",
        ["Diff_LegendWeak"] = "弱差异",
        ["Diff_LegendStrong"] = "强差异",
        ["Diff_PercentFmt"] = "差异 {0}/{1} 像素 ({2:0.0}%)",
        ["Thumbnail_Hint"] = "拖动时间轴预览帧",
        ["Grid_Empty"] = "点击「打开视频」或拖拽文件到此处\n支持 1~9 路对比",
        ["Msg_DiffNeed2"] = "差异叠加需要至少 2 路视频。请先用「打开视频」加载两路。",
        ["Msg_SelectMedia"] = "请先选中一个已打开的媒体",
        ["Msg_CaptureUnavailable"] = "截图失败：窗口帧捕获与像素采样均不可用",
        ["Msg_CaptureFail"] = "截图失败",
        ["Msg_SessionInvalid"] = "会话文件无效或为空",
        ["Msg_OperationFailed"] = "操作失败",
        ["Msg_AppName"] = "3FCompare",
        ["Audio_NoTrack"] = "无音轨",
        // VRR 呈现（内核扩展 F27）
        ["Vrr_SectionTitle"] = "VRR / 可变刷新率",
        ["Vrr_TearingPresent"] = "VRR 低延迟呈现 (G-SYNC/FreeSync，实验)",
        ["Vrr_TearingHint"] = "开启后以 Present(0+ALLOW_TEARING) 呈现，让 G-SYNC/FreeSync 显示器按自身节奏扫描输出（可消除 24fps 内容的 3:2 抖动）。显示器或驱动不支持时自动回退 VSync 锁定。盯帧逐帧对比建议关闭。对新打开的会话生效。",
        ["Vrr_PacingHint"] = "开启后抑制叠加层固定周期的重翻转，使呈现节奏跟随源视频帧率而非叠加层帧率。需与 VRR 低延迟呈现配合使用，在叠加层无活动时消除额外翻转。",
        ["Vsr_SectionTitle"] = "RTX 视频超分辨率 (VSR，实验)",
        ["Vsr_Enable"] = "对新开的会话请求 RTX VSR（Auto 档）",
        ["Vsr_Hint"] = "勾选后，新建的会话向驱动登记 RTX 视频超分辨率请求（内核 FFF3FP_SetVideoSuperResolution(Auto)）；到底用不用由内核逐帧判定，条件包括：渲染适配器为 NVIDIA、源高度 360–1440、画面确实在放大、源纹理可作视频处理器输入。⚠ 勾选本身与状态里的 active=1 都只表示“驱动没有拒绝这次请求”——实测该查询接口对一个伪造的 GUID 也返回 S_OK，因此它不是“画面被增强”的证据。画质档位（1–4/Auto）与总开关由 NVIDIA App 或 NVIDIA 控制面板决定，本程序既不能设置也读不到。若盘上的 FFF.Native.dll 没有这个入口（出货内核目前没有），只记一条告警、会话照常打开。对新打开的会话生效。",
        ["Bluetooth_SectionTitle"] = "蓝牙低延迟（实验）",
        ["Bluetooth_Enable"] = "蓝牙低延迟模式（自动补偿）",
        ["Bluetooth_EnableHint"] = "仅在默认输出是已连接的蓝牙设备时生效；非蓝牙/未连接自动恢复 0。改动对已开会话立即生效。",
        ["Bluetooth_Trim"] = "额外提前量 (ms)：",
        ["Bluetooth_TrimHint"] = "正=音频更早。用于吸收设备真实延迟与 profile 区间中位的偏差；听到声音仍偏晚就增大，偏早就减小。",
        ["Bluetooth_Detect"] = "重新检测",
        ["Bluetooth_Hint"] = "Windows 用户态只能读到 profile（A2DP / HFP / LE Audio），读不到实际 codec；补偿量按 profile 延迟区间中位 + 屏幕刷新周期估计。A2DP 约 150–300ms，HFP 约 100–250ms，LE Audio 约 30–100ms。勾选后下发 SetAudioDelay(L_disp - L_BT)（通常为负=音频提前）；精确值需用下面的微调校准。",
        ["Bluetooth_Status_DisabledPrefix"] = "[未启用] ",
        ["Bluetooth_Status_NotBluetooth"] = "当前默认输出不是蓝牙设备，不补偿。",
        ["Bluetooth_Status_Disconnected"] = "{0} 未连接（{1}），不补偿。",
        ["Bluetooth_Status_Error"] = "蓝牙探测不可用：{0}",
        ["Bluetooth_Status_Format"] = "{0} · {1} 估计 {2}-{3} ms · 屏幕侧≈{4} ms @{5}Hz · 下发 {6} ms",
        ["Scrub_PreviewEnabled"] = "时间轴拖动缩略图预览",
        ["Scrub_SectionTitle"] = "时间轴预览",
        ["Scrub_PreviewHint"] = "拖动时间轴时每 150ms 抓帧显示弹窗。低配设备可关闭，关闭后仅更新时间码和播放头。",
        ["Zoom_Minimap"] = "缩放小地图",

        // ---- 设置窗口「快捷键」节 ----
        // 行标签的键名 = "Keys_" + TransportKeys.Slot 名，槽序 = KeyBindingsSettings 的属性序
        // （= 冲突优先级 = 设置页行序），三处必须同步；漏加任何一条会在
        // LanguageManagerKeysTests.两张语言表键集合一致 判红，界面上则表现为裸键名。
        ["Keys_SectionTitle"] = "快捷键",
        ["Keys_Hint"] = "点击按钮后按下新按键即可改键，Esc 取消；「清除」= 解绑，未绑定的动作不响应键盘。" +
                        "固定功能键（O 打开 / Ctrl+S 导出 / G·V·S 视图模式（G 与 V 同态：网格对比；S：左右拉动）/ C 换分格朝向 / " +
                        "T·Shift+T 底栏折叠 / P 探针 / R 重置视图 / Ctrl+H 侧栏三态 / F11 / 上下键 / F6 / Delete / 1~9）" +
                        "不可绑定，会被当场拒绝。步进量在上一节「步进」里设；「停止」已无界面按钮，只能靠这里绑的键触发。",
        ["Keys_StepSecondBackward"] = "按秒快退",
        ["Keys_StepSecondForward"] = "按秒快进",
        ["Keys_StepFrameBackward"] = "按帧后退",
        ["Keys_StepFrameForward"] = "按帧前进",
        ["Keys_PlayPause"] = "播放/暂停",
        ["Keys_Stop"] = "停止",
        ["Keys_Unbound"] = "未绑定",
        ["Keys_Capturing"] = "按下新按键…",
        ["Keys_CapturingHint"] = "等待按键中…按 Esc 取消。",
        ["Keys_Cancelled"] = "已取消，键位未改动。",
        ["Keys_Clear"] = "清除",
        ["Keys_Reset"] = "恢复默认",
        ["Keys_ResetDone"] = "✓ 已恢复出厂键位（点「确定」才写入配置）",
        ["Keys_Space"] = "空格",
        ["Keys_BoundFmt"] = "✓ 已绑定：{0}",
        ["Keys_ClearedFmt"] = "✓ 已清除「{0}」的绑定（该动作不再响应键盘）",
        ["Keys_ErrReserved"] = "✗ {0} 是固定功能键，不能绑定 —— 换一个键",
        ["Keys_ErrDuplicate"] = "✗ {0} 已绑给「{1}」，请先改掉那一处",
    };

    // 英文文本
    private static readonly Dictionary<string, string> English = new()
    {
        ["Settings_DialogTitle"] = "Settings",

        ["Hardware_EnableHardwareDecode"] = "Enable Hardware Decode (GPU)",
        ["Hardware_DecodeGPU"] = "Decode GPU:",
        ["Hardware_GpuHint"] = "This version does not support GPU selection (uses system default)",

        ["Stepping_StepByFrame"] = "Frame Step Size:",
        ["Stepping_StepBySecond"] = "Second Step Size:",

        ["Window_StartFullscreen"] = "Start in Fullscreen Mode",
        ["Window_HideChrome"] = "Hide Timeline/Toolbar in Fullscreen",

        ["Color_Auto"] = "Auto",
        ["Color_Auto_Long"] = "Auto (by display)",
        ["Color_SDR"] = "SDR Output",
        ["Color_HDRAuto"] = "HDR Output (Auto Detect)",

        ["Layout_DefaultCols"] = "Default Grid Columns:",
        ["Layout_DefaultRows"] = "Default Grid Rows:",

        ["FFmpeg_Path"] = "FFmpeg DLL Directory:",
        ["FFmpeg_Browse"] = "Browse…",
        ["FFmpeg_Hint"] = "Priority: Manual > App Dir DLL > ffmpeg-full/ subdir",
        ["FFmpeg_Test"] = "Test Detection",

        ["Settings_Ok"] = "OK",
        ["Settings_Cancel"] = "Cancel",

        ["Msg_FolderTitle"] = "Select Directory Containing FFmpeg DLL",
        ["Msg_AutoDetect"] = "Leave Empty = Auto Detect (Manual > App Dir > ffmpeg-full/ > PATH)",
        ["Msg_ValidateSuccess"] = "✓ Directory Valid",
        ["Msg_ValidateFailed"] = "✗ Invalid Directory",
        ["Msg_AutoDetectSuccess"] = "✓ Auto Detect: ",
        ["Msg_AutoDetectFailed"] = "FFmpeg Not Found",
        ["Msg_DemoModeTitle"] = "Missing Required Components",
        ["Msg_DemoModeMissingFfmpeg"] = "FFmpeg DLLs (avcodec etc.) not found. The real playback engine cannot start.",

        // Missing-FFmpeg guide dialog: custom buttons (MessageBox cannot localize button text)
        ["Msg_DemoModeClose"] = "Close",
        ["Msg_DemoModeOpenSettings"] = "Open Settings…",
        ["Msg_DemoModeRestartNeeded"] = "FFmpeg path saved.\n\nThe app must restart to load the new FFmpeg detection chain.\n\nRestart now?",

        // ---- 窗口 / 状态栏 / 菜单 / 侧边栏（0.1.4 双语完善新增）----
        ["Win_Title"] = "3FCompare – ICAT Video Frame Comparison",
        ["Menu_File"] = "File(&F)",
        ["Menu_Open"] = "Open Videos…",
        ["Menu_SaveSession"] = "Save Session…",
        ["Menu_LoadSession"] = "Load Session…",
        ["Menu_ExportFrame"] = "Export Current Frame PNG… (Ctrl+S)",
        ["Menu_LoadDynamicMetadata"] = "Load Dynamic Metadata…",
        ["Menu_ClearDynamicMetadata"] = "Clear Injected Dynamic Metadata",
        ["Menu_Exit"] = "Exit",
        ["Menu_View"] = "View(&V)",
        ["Menu_ToggleSingle"] = "Toggle Single/Multi View",
        ["Menu_Fullscreen"] = "Toggle Fullscreen (F11)",
        ["Menu_Probe"] = "Pixel Probe",
        ["Menu_Bookmarks"] = "Bookmarks",
        ["Menu_Offset"] = "Offset Calibration (F6)",
        ["Menu_MediaInfo"] = "Media Info",
        ["Menu_Diff"] = "Diff Overlay",
        ["Menu_Audio"] = "Audio",
        ["Menu_Panels"] = "Panels",
        ["Menu_GridLayout"] = "Grid Layout",
        ["Menu_Grid_2x1"] = "2×1 (Default)",
        ["Menu_Grid_2x2"] = "2×2",
        ["Menu_Grid_3x3"] = "3×3",
        ["Menu_Grid_Auto"] = "Auto",
        // View modes: the mutually exclusive column at the top of the View menu.
        // Identity only — what each mode lays out is reported by the status line after switching.
        ["Menu_ViewMode"] = "View mode",
        ["Menu_Mode_Standard"] = "Grid compare (draggable dividers)",
        ["Menu_Mode_Wipe"] = "Left-right wipe",
        ["Menu_Mode_LayoutEditor"] = "Layout editor (free-form tiling)…",

        // Free-form tiling layout editor (Views/MosaicLayoutEditorWindow)
        ["Layout_Title"] = "Layout editor — free-form tiling",
        ["Layout_Hint"] = "Click a tile, then split it vertically or horizontally. Each tile can show a chosen route. Double-click a tile = vertical split, right-click = horizontal split.",
        ["Layout_SplitV"] = "Split vertical",
        ["Layout_SplitH"] = "Split horizontal",
        ["Layout_Merge"] = "Merge (remove the line)",
        ["Layout_ThisTileShows"] = "This tile shows:",
        ["Layout_Reset"] = "Reset to one tile",
        ["Layout_ResetDone"] = "Reset to a single tile.",
        ["Layout_SelectFirst"] = "Select a tile first.",
        ["Layout_SplitNoEffect"] = "Split had no effect (tile already at its minimum size).",
        ["Layout_SplitV_Done"] = "Split vertically; the new tile took the next route.",
        ["Layout_SplitH_Done"] = "Split horizontally; the new tile took the next route.",
        ["Layout_MergeSkipped"] = "This tile and its neighbour do not show the same route, or they do not form a rectangle — merge skipped.",
        ["Layout_MergeDone"] = "Merged adjacent same-route tiles.",
        ["Layout_Empty"] = "Layout is empty; cannot apply.",
        ["Layout_SplitAtClick"] = "Split at the click position.",
        ["Layout_Confirm"] = "OK",
        ["Layout_Cancel"] = "Cancel",

        // Route picker dialog (Views/RoutePickerWindow)
        ["Menu_Mode_RoutePicker"] = "Choose routes (pick which routes take part)…",
        ["Routes_Title"] = "Choose routes — pick which routes the wipe compares",
        ["Routes_Hint"] = "Each row is one band; choose which route it shows. The same route may appear in several bands (repeat for detail).",
        ["Routes_BandCount"] = "Bands:",
        ["Routes_ResetIdentity"] = "Reset to in-order",
        ["Pb_AddRoute"] = "Add route (pick a file and open one more)…",
        ["Menu_CompareOptions"] = "Compare options",
        ["Menu_Mode_Swap"] = "Swap left/right (AB)",
        ["Menu_Mode_Rotate"] = "Rotate sources across cells",
        ["Menu_AutoCompare"] = "Enter compare mode automatically after opening",
        ["Menu_Timeline"] = "Timeline (T)",
        ["Menu_StatusBar"] = "Status Bar (Shift+T)",
        ["Menu_FloatingTransport"] = "Floating Transport Bar",
        // Sidebar tri-state (expanded / icon rail / fully hidden). Ctrl+H rationale: see MainWindow.OnKeyDown.
        ["Menu_Sidebar"] = "Sidebar (Ctrl+H)",
        ["Menu_Sidebar_Expanded"] = "Expanded",
        ["Menu_Sidebar_Rail"] = "Icon rail",
        ["Menu_Sidebar_Hidden"] = "Hidden",
        ["Menu_Settings"] = "Settings(&S)",
        ["Menu_SettingsDialog"] = "Settings…",
        ["Menu_Settings_Lang"] = "Language",
        ["Status_EngineReal"] = "Engine: FFF.Native (3FP)",
        ["Status_EngineDemo"] = "Engine: Demo Mode (Simulated)",
        ["Status_ReadyOpen"] = "Ready — click Open Videos or drop files",
        ["Status_Ready"] = "Ready — open videos to compare",
        ["Status_DemoHint"] = "Demo mode — open any video to try (synthetic frames)",
        ["Status_GridMode"] = "Grid",
        ["Status_SingleMode"] = "Single",
        // Frame N points to a different instant per slot when frame rates differ
        ["Status_FpsMismatch"] = "Frame rates differ (time-aligned)",
        ["Status_DmLoadedAll"] = "Injected dynamic metadata: {0} entries applied to {1}/{2} lane(s)",
        ["Status_DmLoadedPartial"] = "Dynamic metadata applied to only {1}/{2} lane(s) (others rejected)",
        ["Status_DmLoadedNone"] = "Dynamic metadata injection failed: all {1}/{2} lane(s) rejected (old kernel or payload rejected)",
        ["Status_DmCleared"] = "Cleared injected dynamic metadata ({0}/{1} lane(s))",
        ["Status_DmClearNone"] = "No injected dynamic metadata to clear",
        ["Status_DmNeedMedia"] = "Open a video before loading dynamic metadata",
        ["Msg_DmLoadFailed"] = "Cannot load the dynamic metadata file.",
        // Unlock prompt for the external colour-transform module (shown only when the module is on disk and locked)
        ["Unlock_Title"] = "Colour transform module is locked",
        ["Unlock_Body"] = "A colour transform module was found, but it is not unlocked. Enter the 22-character second segment; the old 8-digit TOTP unlock code is no longer valid. Cancelling leaves this session on the base layer, with no further prompts.",
        ["Unlock_CodeLabel"] = "Second segment (22 Base64url characters)",
        ["Unlock_CodePlaceholder"] = "22-character second segment",
        ["Unlock_Cancel"] = "Cancel / 取消",
        ["Unlock_Confirm"] = "OK / 确定",
        ["Unlock_WrongCode"] = "The second segment was not accepted (attempt {0}/{1}). Enter the 22-character second segment again, or cancel to stay on the base layer.",
        ["Unlock_NotPersisted"] = "The second segment was accepted, but it could not be written to this machine's TPM vault: it works for this run only and must be re-entered after a restart.",
        ["Unlock_VaultOnlyNotice"] = "TBS is not available on this machine. The second segment will be stored in the local TPM, but TPM clock rollback cannot be detected.",
        ["Status_Color"] = "Color",
        // Settings window "Appearance" section
        ["Theme_SectionTitle"] = "Appearance",
        ["Theme_Mode"] = "Theme",
        ["Theme_System"] = "Follow system",
        ["Theme_Light"] = "Light",
        ["Theme_Dark"] = "Dark",
        ["Theme_Hint"] = "Applies immediately; saved on OK, reverted on Cancel.",
        ["Status_ColorModeUnified"] = "Color: HDR status differs across slots — tone mapping unified to HDR",
        ["Align_SectionTitle"] = "Resolution alignment",
        ["Align_Mode"] = "Alignment",
        ["Align_Relative"] = "Relative (same relative area in every lane)",
        ["Align_Pixel"] = "Pixel-accurate (same pixel size in every lane)",
        ["Align_Hint"] = "Applies only to seamless zoom in compare mode. Pixel alignment uses the " +
                         "smallest lane as the base, so higher-resolution lanes are enlarged more " +
                         "(larger windows ⇒ VRAM grows quadratically and may hit the pixel budget).",
        // Injected-hook guard (docs/33 §八): one-shot notice when RTSS/MSI Afterburner is present with 2+ lanes
        ["Status_OverlayHookWarning"] = "RTSS/MSI Afterburner hook detected — multi-lane playback may crash; add 3FCompare.exe to the RTSS exclusion list",
        ["Status_ExportDone"] = "Exported",
        ["Status_Steps"] = "Step",
        // 状态栏主信息条（与中文表同键、同占位符个数，顺序可不同）
        ["Status_ModeRoutesFmt"] = "{0} mode | {1}/9 routes",
        ["Status_StepsFmt"] = " | {0}: {1} frames/{2:0.#}s",
        ["Status_FailedRoutesFmt"] = " | {0} route(s) failed",
        ["Sidebar_Title"] = "Tools",
        ["Tab_Probe"] = "Probe",
        ["Tab_Bookmarks"] = "Bookmarks",
        ["Tab_Offset"] = "Offset",
        ["Tab_Media"] = "Media",
        ["Tab_Audio"] = "Audio",
        ["Mag_Magnifier"] = "Magnifier",
        ["Tb_Play"] = "Play",
        ["Tb_Pause"] = "Pause",
        ["Tb_FramePrevFmt"] = "Back {0} frame(s)",
        ["Tb_FrameNextFmt"] = "Forward {0} frame(s)",
        ["Tb_SecPrevFmt"] = "Back {0} s",
        ["Tb_SecNextFmt"] = "Forward {0} s",
        ["Tb_TipFmt"] = "{0} (shortcut {1})",
        ["Tb_Speed"] = "Playback speed",
        ["Tb_Add"] = "Add lane",
        ["Tb_Remove"] = "Remove lane",
        ["Tb_ColorMode"] = "SDR: Standard Dynamic Range | HDR: High Dynamic Range (auto-detect display)",
        // Settings window "Color" section: how SDR sources are presented on HDR
        // (Advanced Color) displays. Session-level — applies to newly opened
        // sessions, no hot swap for running ones.
        ["SdrScRgb_Mode"] = "SDR wide-gamut / 10-bit presentation",
        ["SdrScRgb_Never"] = "Never (classic SDR swap chain)",
        ["SdrScRgb_Auto"] = "Auto (scRGB when Advanced Color is active)",
        ["SdrScRgb_Hint"] = "When enabled, 10-bit or wide-gamut SDR content is presented through the 16-bit scRGB path on HDR (Advanced Color) displays, avoiding gamut collapse back to Rec.709 and extra processing on the gamma chain. Displays without HDR simply fall back — no effect.",
        ["Probe_Title"] = "Pixel Probe",
        ["Probe_Coord"] = "Coord: --",
        ["Probe_Hint"] = "Hover over a video surface to read pixels\n(pre-colormanaged values)",
        ["Probe_ReadFail"] = "Read failed",
        ["Probe_Bits"] = "8-bit values",
        ["Bookmark_Title"] = "Bookmarks",
        ["Bookmark_NotePlaceholder"] = "Note…",
        // Bookmark/offset button captions: the glyphs (＋ ⇩ ◎ ◀ ▶ ↺) moved into
        // Controls/AppIcons.cs vector geometry and are composed at the call site
        // (BookmarkPanel / OffsetPanel) — the values below are plain text only.
        ["Bookmark_Add"] = "Add Current Frame",
        ["Bookmark_Export"] = "Export…",
        ["Offset_Title"] = "Offset Calibration (relative to Lane 1)",
        ["Offset_Value"] = "Offset: 0ms (0 frames @24fps)",
        ["Offset_ValueFmt"] = "Offset: {0}ms ({1:0.#} frames @{2})",
        ["Offset_Align"] = "Align Here",
        ["Offset_MsMinus"] = "100ms",
        ["Offset_MsPlus"] = "100ms",
        ["Offset_FrameMinus"] = "1 frame",
        ["Offset_FramePlus"] = "1 frame",
        ["Offset_Reset"] = "Reset",
        ["Offset_NotSelected"] = "No lane selected",
        ["MediaInfo_Title"] = "Media Info",
        ["MediaInfo_Empty"] = "Select an opened media to view info",
        ["MediaInfo_File"] = "File",
        ["MediaInfo_Video"] = "— Video —",
        ["MediaInfo_Resolution"] = "Resolution",
        ["MediaInfo_Codec"] = "Codec",
        ["MediaInfo_Framerate"] = "Frame Rate",
        ["MediaInfo_PixelFormat"] = "Pixel Format",
        ["MediaInfo_Color"] = "Color",
        ["MediaInfo_Hdr"] = "HDR",
        ["MediaInfo_DmSource"] = "Dynamic metadata source",
        ["MediaInfo_DmBitstream"] = "Bitstream (from file)",
        ["MediaInfo_DmInjected"] = "Injected (loaded externally)",
        ["MediaInfo_DmUnsupported"] = "Not supported by kernel",
        ["MediaInfo_Frames"] = "Frames",
        ["MediaInfo_Lossless"] = "Lossless",
        ["MediaInfo_Interlaced"] = "Interlaced",
        ["MediaInfo_Yes"] = "Yes",
        ["MediaInfo_No"] = "No",
        ["MediaInfo_Audio"] = "— Audio —",
        ["MediaInfo_AudioCodec"] = "Codec",
        ["MediaInfo_Channels"] = "Channels",
        ["MediaInfo_Container"] = "— Container —",
        ["MediaInfo_Format"] = "Format",
        ["MediaInfo_Duration"] = "Duration",
        ["MediaInfo_Bitrate"] = "Bitrate",
        ["MediaInfo_FileSize"] = "File Size",
        ["Audio_Title"] = "Audio",
        ["Audio_Track"] = "Track:",
        ["Audio_Volume"] = "Volume:",
        ["Audio_Mute"] = "Mute",
        ["Audio_Hint"] = "Track selection applies to real 3FP sessions; no-op in demo mode.",
        ["Timeline_SetA"] = "Set A Point",
        ["Timeline_SetB"] = "Set B Point",
        ["Diff_HeaderFmt"] = "Diff Heatmap  [{0}] vs [{1}]  (click to refresh)",
        ["Diff_SampleFail"] = "Sampling failed",
        ["Diff_LegendWeak"] = "Weak",
        ["Diff_LegendStrong"] = "Strong",
        ["Diff_PercentFmt"] = "Diff {0}/{1} cells ({2:0.0}%)",
        ["Thumbnail_Hint"] = "Drag on the timeline to preview frames",
        ["Grid_Empty"] = "Click Open Videos or drop files here\nSupports 1~9 way comparison",
        ["Msg_DiffNeed2"] = "Diff overlay needs at least 2 videos. Open two first.",
        ["Msg_SelectMedia"] = "Select an opened media first",
        ["Msg_CaptureUnavailable"] = "Capture failed: window capture and pixel sampling unavailable",
        ["Msg_CaptureFail"] = "Capture failed",
        ["Msg_SessionInvalid"] = "Invalid or empty session file",
        ["Msg_OperationFailed"] = "Operation failed",
        ["Msg_AppName"] = "3FCompare",
        ["Audio_NoTrack"] = "No Audio Track",
        // VRR present (kernel extension F27)
        ["Vrr_SectionTitle"] = "VRR / Variable Refresh Rate",
        ["Vrr_TearingPresent"] = "VRR low-latency present (G-SYNC/FreeSync, experimental)",
        ["Vrr_TearingHint"] = "When enabled, frames are presented with Present(0+ALLOW_TEARING) so a G-SYNC/FreeSync display scans out on its own schedule (removes 3:2 judder for 24fps content). Falls back to vsync lock when the display chain does not support tearing. Recommended off for frame-by-frame comparison. Applies to newly opened sessions.",
        ["Vrr_PacingHint"] = "When enabled, suppresses the timed-text layer's periodic keepalive presents so the presentation cadence follows the source video frame rate instead of the overlay frame rate. Requires VRR tearing present for full effect; harmless on vsync-locked displays. Eliminates extra flips on VRR displays when no overlay content is active.",
        ["Vsr_SectionTitle"] = "RTX Video Super Resolution (VSR, experimental)",
        ["Vsr_Enable"] = "Request RTX VSR for newly opened sessions (Auto tier)",
        ["Vsr_Hint"] = "When checked, newly created sessions register an RTX Video Super Resolution request with the driver (kernel FFF3FP_SetVideoSuperResolution(Auto)). Whether it is actually used is decided per frame by the kernel, which requires all of: an NVIDIA adapter backing the renderer, source height between 360 and 1440, a genuine upscale rather than a downscale, and a source texture usable as a video-processor input. WARNING: neither this checkbox nor active=1 in the status means the picture was enhanced - active only records that the driver did not refuse the request. Measured on this driver, the query path returns S_OK even for a fabricated GUID, so it carries no capability information. The quality tier (1-4/Auto) and the global switch belong to NVIDIA App or the NVIDIA Control Panel; this application can neither set nor read them. If the FFF.Native.dll on disk does not export this entry point (the shipping kernel does not yet), a warning is logged and the session opens normally. Applies to newly opened sessions.",
        ["Bluetooth_SectionTitle"] = "Bluetooth Low-Latency (experimental)",
        ["Bluetooth_Enable"] = "Bluetooth low-latency mode (auto compensation)",
        ["Bluetooth_EnableHint"] = "Applies only when the default output is a connected Bluetooth device; otherwise the delay is reset to 0. Changes take effect immediately on open sessions.",
        ["Bluetooth_Trim"] = "Extra lead (ms):",
        ["Bluetooth_TrimHint"] = "Positive = audio earlier. Use it to absorb the gap between the device's real latency and the profile midpoint; increase if sound still lags, decrease if it leads.",
        ["Bluetooth_Detect"] = "Detect again",
        ["Bluetooth_Hint"] = "Windows user mode exposes only the profile (A2DP / HFP / LE Audio), never the negotiated codec; compensation uses the profile range midpoint plus the display refresh cycle. A2DP is about 150-300ms, HFP 100-250ms, LE Audio 30-100ms. When enabled, SetAudioDelay(L_disp - L_BT) is applied (negative = audio earlier). Calibrate with the trim below.",
        ["Bluetooth_Status_DisabledPrefix"] = "[disabled] ",
        ["Bluetooth_Status_NotBluetooth"] = "The default output is not a Bluetooth device; no compensation.",
        ["Bluetooth_Status_Disconnected"] = "{0} is not connected ({1}); no compensation.",
        ["Bluetooth_Status_Error"] = "Bluetooth detection unavailable: {0}",
        ["Bluetooth_Status_Format"] = "{0} · {1} estimate {2}-{3} ms · display≈{4} ms @{5}Hz · applied {6} ms",
        ["Scrub_PreviewEnabled"] = "Timeline scrub thumbnail preview",
        ["Scrub_SectionTitle"] = "Timeline Preview",
        ["Scrub_PreviewHint"] = "Captures frames every 150ms during timeline drag to show a popup preview. Disable on low-end devices; only the timecode and playhead update when disabled.",
        ["Zoom_Minimap"] = "Zoom minimap",

        // ---- Settings window "Keyboard shortcuts" section ----
        // Row label keys are "Keys_" + TransportKeys.Slot names; slot order equals
        // KeyBindingsSettings property order (= conflict priority = row order).
        // Missing entries show up as raw key names in the UI and fail the key-parity test.
        ["Keys_SectionTitle"] = "Keyboard shortcuts",
        ["Keys_Hint"] = "Click a button, then press the new key; Esc cancels. Clear = unbind, an unbound action stops responding to the keyboard. " +
                        "Fixed keys (O open / Ctrl+S export / G·V·S view modes (G and V both enter grid compare; S = wipe) / C cycle the grid split / " +
                        "T·Shift+T bottom bars / P probe / R reset view / Ctrl+H sidebar tri-state / F11 / Up·Down / F6 / Delete / 1~9) cannot be rebound and are rejected on the spot. " +
                        "Step sizes are in the previous section; \"Stop\" has no toolbar button any more — it only fires from a key bound here.",
        ["Keys_StepSecondBackward"] = "Step back (seconds)",
        ["Keys_StepSecondForward"] = "Step forward (seconds)",
        ["Keys_StepFrameBackward"] = "Step back (frames)",
        ["Keys_StepFrameForward"] = "Step forward (frames)",
        ["Keys_PlayPause"] = "Play/Pause",
        ["Keys_Stop"] = "Stop",
        ["Keys_Unbound"] = "Unbound",
        ["Keys_Capturing"] = "Press a key…",
        ["Keys_CapturingHint"] = "Waiting for a key… press Esc to cancel.",
        ["Keys_Cancelled"] = "Cancelled — binding unchanged.",
        ["Keys_Clear"] = "Clear",
        ["Keys_Reset"] = "Restore defaults",
        ["Keys_ResetDone"] = "✓ Default keys restored (written to the config only on OK)",
        ["Keys_Space"] = "Space",
        ["Keys_BoundFmt"] = "✓ Bound: {0}",
        ["Keys_ClearedFmt"] = "✓ Cleared the binding of \"{0}\" (the action no longer responds to the keyboard)",
        ["Keys_ErrReserved"] = "✗ {0} is a fixed function key and cannot be bound — pick another key",
        ["Keys_ErrDuplicate"] = "✗ {0} is already bound to \"{1}\" — change that one first",
    };

    public static string T(string key)
    {
        var dict = IsEnglish ? English : Chinese;
        return dict.TryGetValue(key, out var text) ? text : key;
    }

    /// <summary>格式化资源字符串（支持 {0}/{1}… 占位符）。key 缺失时返回 key。</summary>
    public static string Tf(string key, params object[] args)
    {
        var s = T(key);
        try
        {
            // 必须显式指定 CultureInfo：string.Format 默认取 CurrentCulture，
            // 但显式写出来既是静态分析的硬性要求（CA1305），也把语义钉死 ——
            // 这里是**显示给用户**的数字（{1:0.#} 帧 / {2:0.0}%），应当跟随用户区域设置
            // （de-DE 显示逗号小数点是正确行为）；若将来出现需要被再次解析的格式化文本，
            // 那才该用 InvariantCulture。
            return string.Format(CultureInfo.CurrentCulture, s, args);
        }
        catch { return s; }
    }

    /// <summary>轻量自检：返回"一张表有、另一张表没有"的键（格式 "语言:键"）。
    /// <para>为什么提供它：缺键不会抛异常也不会报错，只在界面上原样显示 key，
    /// 靠肉眼很难发现（Status_ColorModeUnified 就是这样漏掉的）。
    /// 供自检/测试断言调用；正常路径不调用，无运行时开销。</para></summary>
    public static IReadOnlyList<string> FindMissingKeys()
    {
        var missing = new List<string>();
        foreach (var key in Chinese.Keys)
            if (!English.ContainsKey(key)) missing.Add("English:" + key);
        foreach (var key in English.Keys)
            if (!Chinese.ContainsKey(key)) missing.Add("Chinese:" + key);
        return missing;
    }
}
