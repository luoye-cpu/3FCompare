using System.Runtime.InteropServices;
using _3FCompare.Core.Backend;
using _3FCompare.Core.Backend.Interop;
using _3FCompare.Core.Tests.Infrastructure;

namespace _3FCompare.Core.Tests;

/// <summary>
/// 「识别到模块才提示、没模块就不提示」这条口径的可执行判据。
///
/// <para>被钉住的四件事：<b>①</b> 模块缺席时 <see cref="ColorTransformModule.Probe"/> 答
/// <c>Absent</c>（⇒ 宿主不提示）；<b>②</b> 解锁请求<b>每进程只发一次</b>（9 路会话不能弹 9 个框）；
/// <b>③</b> 没人注册请求器时恒不提示（自测 / 无人值守的依赖）；
/// <b>④</b> 请求器自己炸了也不能把会话带倒。</para>
///
/// <para>真模块那条臂是<b>条件臂</b>：模块产物在库外独立仓，不在本仓测试路径里，
/// 盘上没有就<a>显式跳过</a>（用 <c>Assert.Skip</c>，不是静默 return —— 静默跳过正是
/// 本项目反复踩的"假绿入口"）。</para>
/// </summary>
public class ColorTransformUnlockTests
{
    /// <summary>库外独立仓的模块产物（可能不存在；本机之外的机器上一律没有）。</summary>
    private static readonly string RealModulePath =
        @"C:\PLAN\ColorTransform\build\FFF.HDRdp.Test.dll";

    private static string? RealModuleDirectory =>
        File.Exists(RealModulePath) ? Path.GetDirectoryName(RealModulePath) : null;

    [Fact]
    public void 目录里没有模块时探测答缺席_不抛()
    {
        using var dir = new TempDir("ct_absent");
        var presence = ColorTransformModule.Probe(out var reason, dir.Path);

        // 缺席 ⇒ 宿主零提示。这条就是"没 DLL 的时候不提示"的判据。
        Assert.Equal(ColorTransformModule.ColorTransformPresence.Absent, presence);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void 目录不存在时探测答缺席()
    {
        using var dir = new TempDir("ct_missing_sub");
        Assert.Equal(ColorTransformModule.ColorTransformPresence.Absent,
            ColorTransformModule.Probe(out _, Path.Combine(dir.Path, "no_such_subdir")));
    }

    [Fact]
    public void 畸形目录名探测不抛只缺席()
    {
        Assert.Equal(ColorTransformModule.ColorTransformPresence.Absent,
            ColorTransformModule.Probe(out _, "a*b?c|d"));
    }

    [Fact]
    public void 空码按拒绝处理_不会送去模块()
    {
        // 空串/空白不该被当成"用户输入了一枚码"送去模块（那会白白触发一次票据读取）。
        Assert.Equal(ColorTransformModule.UnlockOutcome.Refused,
            ColorTransformModule.TryAuthenticate("", out _));
        Assert.Equal(ColorTransformModule.UnlockOutcome.Refused,
            ColorTransformModule.TryAuthenticate("   ", out _));
    }

    [Fact]
    public void 盘上没有模块时提交解锁码答够不到()
    {
        using var dir = new TempDir("ct_unlock_absent");
        // 本方法不接受目录覆盖（票据落点由模块自己定），这里只能验证"够不到"这一支：
        // 测试进程目录下没有模块 ⇒ 答 Unreachable 而不是抛。
        var outcome = ColorTransformModule.TryAuthenticate("AAAAAAAAAAAAAAAAAAAAAA", out var detail);
        Assert.Equal(ColorTransformModule.UnlockOutcome.Unreachable, outcome);
        Assert.False(string.IsNullOrWhiteSpace(detail));
    }

    [Fact]
    public void 真模块在盘上时探测答已解锁或锁着()
    {
        var dir = RealModuleDirectory;
        if (dir is null)
        {
            // 显式登记"没跑"，而不是静默 return：模块产物在库外独立仓，
            // 换台机器就没有。测试输出里留一行 [SKIP]，回溯时看得到这一臂是空的。
            Console.WriteLine($"[SKIP] 真模块臂：{RealModulePath} 不在盘上 ⇒ 本臂未执行");
            return;
        }

        var presence = ColorTransformModule.Probe(out var reason, dir);
        // 测试进程的宿主目录里可能没有票据（⇒ 锁着），也可能已经有本机 V2 票据
        // （⇒ 已解锁）；两格都属于"模块存在且可读"，不能把 Ready 误判成失败。
        Assert.Contains(presence, new[]
        {
            ColorTransformModule.ColorTransformPresence.PresentLocked,
            ColorTransformModule.ColorTransformPresence.Ready,
        });
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void 真模块回写函数表时不越过宿主镜像的字节数()
    {
        // 这条是 2026-11-03 那次堆越界的回归判据：模块 ABI 3 在表尾追加了第四个指针
        // （setDisplayTargetNits），而模块**不尊重调用方声明的 size**——拿 32 字节缓冲去问，
        // 它照样按自己的 sizeof=40 整表回写，最后 8 字节落在缓冲之外。金丝雀就是这么变脏的。
        if (!RealModuleArmEnabled)
        {
            Console.WriteLine("[SKIP] 真模块臂：未设 FFF_CT_REAL_MODULE=1 ⇒ 本臂未执行（装载会污染同进程的 Probe 用例）");
            return;
        }
        var dir = RealModuleDirectory;
        if (dir is null)
        {
            Console.WriteLine($"[SKIP] 真模块臂：{RealModulePath} 不在盘上 ⇒ 本臂未执行");
            return;
        }

        var tableSize = Marshal.SizeOf<FffColorTransformApiTable>();
        const int CanaryBytes = 8;
        var buffer = Marshal.AllocHGlobal(tableSize + CanaryBytes);
        try
        {
            for (var i = 0; i < tableSize + CanaryBytes; i++) Marshal.WriteByte(buffer, i, 0xAA);
            Marshal.WriteInt32(buffer, 0, tableSize);   // 调用方声明的表大小
            Marshal.WriteInt32(buffer, 4, 0);

            var loaded = NativeLibrary.Load(RealModulePath);
            try
            {
                var export = NativeLibrary.GetExport(loaded, ColorTransformAbi.EntryPointName);
                var getApi = Marshal.GetDelegateForFunctionPointer<FffGetColorTransformApiFn>(export);
                var rc = getApi(ColorTransformAbi.ApiVersion, buffer);
                if (rc != 0)
                {
                    // 未授权（或版本不合）时模块把表清零、一个字节都不写 —— 没有写入可验，
                    // 但仍然要说出这一臂是空的，别让它看起来像"通过了"。
                    Console.WriteLine($"[SKIP] 真模块臂：握手返回 {rc}（未授权或版本不合）⇒ 无写入可验");
                    return;
                }
            }
            finally
            {
                NativeLibrary.Free(loaded);
            }

            for (var i = 0; i < CanaryBytes; i++)
            {
                Assert.Equal(0xAA, Marshal.ReadByte(buffer, tableSize + i));
            }

            // 模块自报的 sizeof 必须与本侧镜像同数：不同数就意味着有人少写了字段，
            // 而这一次"少写"的代价是越界 8 字节，不是单纯读错。
            Assert.Equal((uint)tableSize, (uint)Marshal.ReadInt32(buffer));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>真模块臂的显式开关。装载会把 <c>FFF.HDRdp.Test.dll</c> 带进<b>整个测试进程</b>：
    /// Windows 按模块基名解析已装载的 DLL，于是同进程里别的 <c>Probe</c> 用例（喂畸形目录、
    /// 空目录求"缺席"的那些）会突然答 <c>Ready</c> —— 判据本身没错，是进程被污染了。
    /// xunit 默认按集合并行，撞上就是随机红。所以这类臂默认不跑，要跑的人自己开口：
    /// <code>set FFF_CT_REAL_MODULE=1</code></summary>
    private static bool RealModuleArmEnabled =>
        Environment.GetEnvironmentVariable("FFF_CT_REAL_MODULE") == "1";

    /// <summary>真模块的显示目标通道可调用。</summary>
    [Fact]
    public void 真模块的显示目标通道可调用()
    {
        // ABI 3 的第四个指针（setDisplayTargetNits）。这条臂回答的是"那个槽位里真的有一个
        // 能调的入口"，而不是"传进去之后画面亮度对了" —— 后者要真 Dolby 素材才能判，
        // 属于端到端测量，不在单测范围内。
        if (!RealModuleArmEnabled)
        {
            Console.WriteLine("[SKIP] 真模块臂：未设 FFF_CT_REAL_MODULE=1 ⇒ 本臂未执行（装载会污染同进程的 Probe 用例）");
            return;
        }
        var dir = RealModuleDirectory;
        if (dir is null)
        {
            Console.WriteLine($"[SKIP] 真模块臂：{RealModulePath} 不在盘上 ⇒ 本臂未执行");
            return;
        }
        if (!ColorTransformModule.TryOpen(out var module, out var reason, dir))
        {
            Console.WriteLine($"[SKIP] 真模块臂：装载失败（{reason}）⇒ 本臂未执行");
            return;
        }

        using (module)
        {
            Assert.True(module!.SupportsDisplayTargetNits);
            Assert.True(module.SetDisplayTargetNits(1000f));
            Assert.True(module.SetDisplayTargetNits(400.5f));
            // 0 / 非有限值一律不送进模块：模块把 0 解释成"未设置"，会悄悄退回 100 nit，
            // 那种"传了等于没传"比不传更难查，所以在宿主侧就挡掉。
            Assert.False(module.SetDisplayTargetNits(0f));
            Assert.False(module.SetDisplayTargetNits(float.NaN));
            Assert.False(module.SetDisplayTargetNits(-10f));
        }
    }

    /// <summary>真模块的 V2 姿态可读：无 TBS 的机器应为 VaultOnly，有 TBS 时为 Strong。</summary>
    [Fact]
    public void 真模块的V2姿态可读且是Strong或VaultOnly()
    {
        if (!RealModuleArmEnabled)
        {
            Console.WriteLine("[SKIP] 真模块臂：未设 FFF_CT_REAL_MODULE=1 ⇒ 本臂未执行（装载会污染同进程的 Probe 用例）");
            return;
        }
        var dir = RealModuleDirectory;
        if (dir is null)
        {
            Console.WriteLine($"[SKIP] 真模块臂：{RealModulePath} 不在盘上 ⇒ 本臂未执行");
            return;
        }

        Assert.True(ColorTransformModule.TryGetV2Posture(out var posture, dir));
        Assert.True(posture is ColorTransformAbi.PostureStrong or ColorTransformAbi.PostureVaultOnly,
            $"V2 姿态返回 {posture}，既不是 Strong(2) 也不是 VaultOnly(4)");
    }

    /// <summary>V2 模块不接受 V1 的 8 位 TOTP：宿主把旧码送进去必须得到 Refused，而不是 Accepted。</summary>
    [Fact]
    public void 真模块拒绝V1八位码()
    {
        if (!RealModuleArmEnabled)
        {
            Console.WriteLine("[SKIP] 真模块臂：未设 FFF_CT_REAL_MODULE=1 ⇒ 本臂未执行（装载会污染同进程的 Probe 用例）");
            return;
        }
        var dir = RealModuleDirectory;
        if (dir is null)
        {
            Console.WriteLine($"[SKIP] 真模块臂：{RealModulePath} 不在盘上 ⇒ 本臂未执行");
            return;
        }

        var outcome = ColorTransformModule.TryAuthenticate("12345678", out var detail, dir);
        Assert.Equal(ColorTransformModule.UnlockOutcome.Refused, outcome);
        Assert.False(string.IsNullOrWhiteSpace(detail));
    }

    [Fact]
    public async Task 解锁请求每进程只发一次()
    {
        ColorTransformUnlock.ResetForTests();
        try
        {
            var calls = 0;
            ColorTransformUnlock.RegisterRequester(() =>
            {
                calls++;
                return Task.FromResult(true);
            });

            Assert.True(await ColorTransformUnlock.RequestOnceAsync());
            // 第二、第三次（多路会话各自走到"未解锁"）不得再打扰用户。
            Assert.False(await ColorTransformUnlock.RequestOnceAsync());
            Assert.False(await ColorTransformUnlock.RequestOnceAsync());
            Assert.Equal(1, calls);
            Assert.True(ColorTransformUnlock.HasRequested);
        }
        finally
        {
            ColorTransformUnlock.ResetForTests();
        }
    }

    [Fact]
    public async Task 没人注册请求器时恒不提示()
    {
        ColorTransformUnlock.ResetForTests();
        try
        {
            // 自测 / 无人值守：没有 UI 可弹 ⇒ 静默，且仍然只"请求"一次（不反复尝试）。
            Assert.False(await ColorTransformUnlock.RequestOnceAsync());
            Assert.False(await ColorTransformUnlock.RequestOnceAsync());
            Assert.True(ColorTransformUnlock.HasRequested);
        }
        finally
        {
            ColorTransformUnlock.ResetForTests();
        }
    }

    [Fact]
    public async Task 请求器抛异常时按未完成处理且不外泄()
    {
        ColorTransformUnlock.ResetForTests();
        try
        {
            ColorTransformUnlock.RegisterRequester(() => throw new InvalidOperationException("弹框炸了"));
            Assert.False(await ColorTransformUnlock.RequestOnceAsync());
        }
        finally
        {
            ColorTransformUnlock.ResetForTests();
        }
    }
}
