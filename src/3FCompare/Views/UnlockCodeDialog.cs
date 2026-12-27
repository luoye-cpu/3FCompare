using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using _3FCompare.Core.Backend;
using _3FCompare.Localization;
using _3FCompare.Themes;

namespace _3FCompare.Views;

/// <summary>
/// 二级码输入对话框：**只有盘上真的有那枚色彩变换模块、且它还没解锁**时才会出现。
///
/// <para><b>为什么单独一个框、而不是复用 <see cref="MessageBox"/></b>：那个只有"是/否"两个按钮，
/// 没有输入位；而"输码 → 校验 → 错了再输"是一段闭环，得放在有 UI 的这一侧——
/// Core 侧只关心"最后成没成"（见 <c>ColorTransformUnlock</c> 的注释）。</para>
///
/// <para><b>三条纪律</b>：
/// <b>① 码不进日志</b>——这里不记、Core 侧也不记，只记"接受/拒绝"；
/// <b>② 文案中性</b>——不出现任何厂家商标字样（与全仓 HDRdp 中性化同一条线），
/// V2 文案只由本仓维护，直接引用模块 <c>StatusText</c> 会破坏中英切换；
/// <b>③ 错了可以说，但不能无限弹</b>——连续错 <see cref="MaxAttempts"/> 次即放弃，
/// 放弃与取消都回到"本次按基础层出画"，不再打扰。</para>
/// </summary>
public static class UnlockCodeDialog
{
    /// <summary>连续输错的上限。超过即放弃（回落到基础层出画，本次进程不再提示）。</summary>
    public const int MaxAttempts = 5;

    /// <summary>显示并跑完整套闭环，返回"最终是否解锁成功"。</summary>
    public static async Task<bool> ShowAsync(Window owner)
    {
        // V2 姿态只用于解释，不参与放行：VaultOnly 下二级码仍可保存，只是没有
        // TBS 时钟可用于回滚检测。读不到姿态（旧件/无模块）时保持原来的中性文案。
        var vaultOnly = ColorTransformModule.TryGetV2Posture(out var posture)
            && posture == ColorTransformModule.V2PostureVaultOnly;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var wrong = attempt > 1;
            var code = await PromptOnceAsync(owner, wrong, attempt, vaultOnly).ConfigureAwait(true);
            if (code is null) return false;              // 取消 / 关闭窗口

            var outcome = ColorTransformModule.TryAuthenticate(code, out var detail);
            switch (outcome)
            {
                case ColorTransformModule.UnlockOutcome.Accepted:
                    return true;

                case ColorTransformModule.UnlockOutcome.AcceptedNotPersisted:
                    // 二级码是对的，但没能进 TPM 保险箱（例如 TPM 被策略禁用）：
                    // 本次进程能用，重启后要重输。这句必须说清，否则用户以为"没成功"。
                    await MessageBox.Show(owner,
                        LanguageManager.T("Unlock_Title"),
                        LanguageManager.T("Unlock_NotPersisted"),
                        LanguageManager.T("Settings_Ok")).ConfigureAwait(true);
                    return true;

                case ColorTransformModule.UnlockOutcome.Refused:
                    // 码不对（或模块返回了看不懂的值）：换文案再给一次机会。
                    if (!string.IsNullOrEmpty(detail))
                        System.Console.Error.WriteLine($"[Unlock] 拒绝原因：{detail}");
                    continue;

                default:
                    // 够不到模块 / 不含解锁入口：这不是"码对不对"的问题，
                    // 再弹下去只是让用户白试，直接放弃并回到静默。
                    if (!string.IsNullOrEmpty(detail))
                        System.Console.Error.WriteLine($"[Unlock] 无法提交：{detail}");
                    return false;
            }
        }
        return false;
    }

    /// <summary>弹一次窗口，返回用户输入的码；取消/关闭返回 null。</summary>
    private static Task<string?> PromptOnceAsync(Window owner, bool showWrongHint, int attempt,
        bool vaultOnly)
    {
        var dlg = new Window
        {
            Title = LanguageManager.T("Unlock_Title"),
            Width = 520, Height = vaultOnly ? 310 : 270,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        ThemePalette.SetBrush(dlg, Window.BackgroundProperty, "BgBrush");

        var bodyText = showWrongHint
            ? LanguageManager.Tf("Unlock_WrongCode", attempt, MaxAttempts)
            : LanguageManager.T("Unlock_Body");
        if (vaultOnly)
            bodyText += "\n\n" + LanguageManager.T("Unlock_VaultOnlyNotice");
        var body = new TextBlock
        {
            Text = bodyText,
            TextWrapping = TextWrapping.Wrap, FontSize = 13,
            Margin = new Avalonia.Thickness(16, 16, 16, 8),
        };

        var label = new TextBlock
        {
            Text = LanguageManager.T("Unlock_CodeLabel"), FontSize = 12,
            Margin = new Avalonia.Thickness(16, 0, 16, 4),
        };
        var input = new TextBox
        {
            FontSize = 14,
            Margin = new Avalonia.Thickness(16, 0, 16, 12),
            // V2 是 22 字符 Base64url；上限只是输入护栏，合法性仍由模块判定。
            MaxLength = 22,
            PlaceholderText = LanguageManager.T("Unlock_CodePlaceholder"),
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Avalonia.Thickness(16),
        };
        var cancel = new Button { Content = LanguageManager.T("Unlock_Cancel"), Width = 110, Height = 30 };
        var ok = new Button { Content = LanguageManager.T("Unlock_Confirm"), Width = 110, Height = 30 };

        string? result = null;
        void Submit()
        {
            var text = input.Text?.Trim() ?? string.Empty;
            if (text.Length == 0) { dlg.Close(); return; }   // 空输入＝取消
            result = text;
            dlg.Close();
        }
        ok.Click += (_, _) => Submit();
        cancel.Click += (_, _) => dlg.Close();
        // Enter 提交：22 位 Base64url 输完直接回车是最自然的动作。
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) Submit();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var form = new StackPanel { Orientation = Orientation.Vertical };
        form.Children.Add(label);
        form.Children.Add(input);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var scroll = new ScrollViewer { Content = body };
        DockPanel.SetDock(scroll, Dock.Top);
        root.Children.Add(scroll);
        root.Children.Add(form);
        dlg.Content = root;

        var tcs = new TaskCompletionSource<string?>();
        dlg.Closed += (_, _) => tcs.TrySetResult(result);
        dlg.ShowDialog(owner);
        return tcs.Task;
    }
}
