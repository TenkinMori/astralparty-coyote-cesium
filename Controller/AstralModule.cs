using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DGLabGameController.Core.Config;
using DGLabGameController.Core.DGLabApi;
using DGLabGameController.Core.Debug;
using DGLabGameController.Core.Module;

namespace AstralPartyEvents;

public sealed class AstralModule : ModuleBase
{
    public override string ModuleId => "AstralPartyEvents";
    public override string Name => "吉星派对 · 对局事件";
    public override string Description => "接收本机吉星派对事件，显示最近 100 条记录，并可按规则调用控制器的一键开火输出。";
    public override string Author => "TenkinMori";
    public override string Version => "0.9.1";
    public override int CompatibleApiVersion => 10087;
    protected override UserControl CreatePage() => new EventPage();
}

public sealed class EventPage : UserControl, IDisposable
{
    static readonly string[] Names = { "掉血", "倒地", "复活", "升星", "星币减少", "回血", "获得星币" };

    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gainsboro };
    readonly ListBox records = new();
    readonly Button toggle = new() { Content = "开始接收", Padding = new Thickness(14, 6, 14, 6) };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly byte[] buffer = new byte[256];

    readonly OutputSettings settings;
    readonly OutputEvaluator evaluator;
    readonly string configPath;
    readonly CheckBox outputOn = new();
    readonly TextBox globalCooldownBox = new() { Width = 55 };
    readonly TextBox maxStrengthBox = new() { Width = 55 };
    readonly TextBlock outputStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    readonly ListBox outputRecords = new() { Height = 110, Margin = new Thickness(0, 6, 0, 0) };
    readonly List<RuleRow> ruleRows = new();
    Socket? receiver;
    int count;
    bool disposed;

    sealed class RuleRow
    {
        public CheckBox Enabled = null!;
        public TextBox Strength = null!;
        public TextBox PerAmount = null!;
        public TextBox TimeMs = null!;
        public TextBox CooldownMs = null!;
        public TextBox PulseId = null!;
        public CheckBox Override = null!;
    }

    public EventPage()
    {
        configPath = Path.Combine(AppConfig.ModulesPath, "AstralPartyEvents", "output.json");
        settings = OutputSettings.Load(configPath, out string loadError);
        evaluator = new OutputEvaluator(settings);

        var panel = new DockPanel { Margin = new Thickness(20) };
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = "吉星派对 · 对局事件", FontSize = 21, Margin = new Thickness(0, 0, 0, 10), Foreground = Brushes.White });
        header.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var clear = new Button { Content = "清空记录", Margin = new Thickness(10, 0, 0, 0), Padding = toggle.Padding };
        clear.Click += (_, _) => records.Items.Clear();
        toggle.Click += (_, _) => { if (receiver == null) Start(); else Stop("接收已暂停"); };
        buttons.Children.Add(toggle);
        buttons.Children.Add(clear);
        header.Children.Add(buttons);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);

        var tabs = new TabControl { Margin = new Thickness(0, 12, 0, 0) };
        tabs.Items.Add(new TabItem { Header = "事件记录", Content = records });
        tabs.Items.Add(new TabItem { Header = "设备输出 · 一键开火", Content = BuildOutputPage() });
        panel.Children.Add(tabs);

        Content = panel;
        timer.Tick += Read;
        Start();

        if (!string.IsNullOrEmpty(loadError))
            SetOutputStatus("输出规则读取失败，已使用默认值：" + loadError);
        else
            SetOutputStatus("设备输出未启用（总开关默认关闭）。");
    }

    FrameworkElement BuildOutputPage()
    {
        var stack = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        stack.Children.Add(new TextBlock
        {
            Text = "设备输出调用控制器现有的「一键开火」接口。只在控制器里的 DG-LAB 服务在线、且已连接设备时才会真正作用于设备。默认关闭，每次启动控制器都需重新勾选。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray
        });

        outputOn.Content = "启用设备输出（本次控制器运行有效）";
        outputOn.Margin = new Thickness(0, 12, 0, 0);
        outputOn.FontWeight = FontWeights.SemiBold;
        outputOn.Checked += (_, _) =>
        {
            settings.Enabled = true;
            SetOutputStatus("设备输出已启用：等待对局事件，将按已保存的规则调用一键开火。");
        };
        outputOn.Unchecked += (_, _) =>
        {
            settings.Enabled = false;
            SetOutputStatus("设备输出已关闭。");
        };
        stack.Children.Add(outputOn);

        var globals = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        globals.Children.Add(Field("全局冷却 (ms)", globalCooldownBox, "两次任意开火之间的最小间隔；0 表示不限制。"));
        globals.Children.Add(Field("单次最高强度", maxStrengthBox, "规则算出的强度封顶（1–200）。控制器服务端和设备的强度上限可能更低。"));
        stack.Children.Add(globals);

        stack.Children.Add(new TextBlock
        {
            Text = "强度 = 强度 + (变化量 − 1) × 每点+，再受「单次最高强度」限制；变化量为游戏端单次采样值。时长为 1–30000 ms。冷却内到达的事件直接丢弃，不补发。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
            Margin = new Thickness(0, 8, 0, 0)
        });

        stack.Children.Add(BuildRuleList());

        var save = new Button { Content = "保存规则", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 12, 8, 0) };
        save.Click += (_, _) => SaveSettings();
        var reset = new Button { Content = "恢复默认", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 12, 0, 0) };
        reset.Click += (_, _) => ResetDefaults();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(save);
        actions.Children.Add(reset);
        stack.Children.Add(actions);

        stack.Children.Add(outputStatus);
        stack.Children.Add(new TextBlock { Text = "输出记录", Foreground = Brushes.DimGray, Margin = new Thickness(0, 10, 0, 0) });
        stack.Children.Add(outputRecords);

        FillFields();
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack };
    }

    static StackPanel Field(string label, TextBox box, string? tip = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0) };
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        box.Margin = new Thickness(6, 0, 0, 0);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        if (tip != null) box.ToolTip = tip;
        panel.Children.Add(box);
        return panel;
    }

    StackPanel BuildRuleList()
    {
        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < Names.Length; i++)
        {
            var row = new RuleRow();
            var card = new StackPanel { Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 0) };

            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(new TextBlock { Text = Names[i], FontWeight = FontWeights.SemiBold, Width = 70, VerticalAlignment = VerticalAlignment.Center });
            var enabled = new CheckBox { Content = "启用", VerticalAlignment = VerticalAlignment.Center, ToolTip = "启用这条事件的输出规则" };
            top.Children.Add(enabled);
            card.Children.Add(top);
            row.Enabled = enabled;

            var fields = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };

            row.Strength = NumBox(46, 3, "基础强度；变化量为 1 时使用这个值");
            fields.Children.Add(Field("强度", row.Strength));

            row.PerAmount = NumBox(46, 3, "变化量每多 1 点，强度增加多少");
            fields.Children.Add(Field("每点+", row.PerAmount));

            row.TimeMs = NumBox(58, 5, "一键开火的持续时长（毫秒，1–30000）");
            fields.Children.Add(Field("时长(ms)", row.TimeMs));

            row.CooldownMs = NumBox(62, 6, "同一事件两次输出之间的最小间隔（毫秒）");
            fields.Children.Add(Field("冷却(ms)", row.CooldownMs));

            row.PulseId = new TextBox { Width = 110, MaxLength = 128, Margin = new Thickness(6, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "指定波形 ID；留空使用控制器当前波形" };
            fields.Children.Add(Field("波形ID", row.PulseId));

            row.Override = new CheckBox { Content = "覆盖计时", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), ToolTip = "勾选：覆盖上一次开火的剩余时长；不勾：时长叠加" };
            fields.Children.Add(row.Override);

            card.Children.Add(fields);
            list.Children.Add(card);
            ruleRows.Add(row);
        }
        return list;
    }


    static TextBox NumBox(double width, int maxLength, string tip) => new()
    {
        Width = width,
        MaxLength = maxLength,
        Margin = new Thickness(6, 3, 6, 3),
        VerticalContentAlignment = VerticalAlignment.Center,
        ToolTip = tip
    };

    void FillFields()
    {
        globalCooldownBox.Text = settings.GlobalCooldownMs.ToString(CultureInfo.InvariantCulture);
        maxStrengthBox.Text = settings.MaxStrength.ToString(CultureInfo.InvariantCulture);
        for (int i = 0; i < ruleRows.Count && i < settings.Rules.Length; i++)
        {
            var rule = settings.Rules[i];
            var row = ruleRows[i];
            row.Enabled.IsChecked = rule.Enabled;
            row.Strength.Text = rule.Strength.ToString(CultureInfo.InvariantCulture);
            row.PerAmount.Text = rule.PerAmount.ToString(CultureInfo.InvariantCulture);
            row.TimeMs.Text = rule.TimeMs.ToString(CultureInfo.InvariantCulture);
            row.CooldownMs.Text = rule.CooldownMs.ToString(CultureInfo.InvariantCulture);
            row.PulseId.Text = rule.PulseId;
            row.Override.IsChecked = rule.Override;
        }
    }

    bool ReadFields(out string error)
    {
        error = "";
        if (!int.TryParse(globalCooldownBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int globalCooldown)) { error = "全局冷却需要填写整数"; return false; }
        if (!int.TryParse(maxStrengthBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxStrength)) { error = "单次最高强度需要填写整数"; return false; }

        var rules = new OutputRule[Names.Length];
        for (int i = 0; i < Names.Length; i++)
        {
            var row = ruleRows[i];
            if (!TryParse(row.Strength, Names[i] + " 强度", out int strength) ||
                !TryParse(row.PerAmount, Names[i] + " 每点+", out int perAmount) ||
                !TryParse(row.TimeMs, Names[i] + " 时长", out int timeMs) ||
                !TryParse(row.CooldownMs, Names[i] + " 冷却", out int cooldownMs))
            {
                error = "请检查每个事件行的数值，必须是整数";
                return false;
            }
            rules[i] = new OutputRule
            {
                Enabled = row.Enabled.IsChecked == true,
                Strength = strength,
                PerAmount = perAmount,
                TimeMs = timeMs,
                CooldownMs = cooldownMs,
                PulseId = row.PulseId.Text.Trim(),
                Override = row.Override.IsChecked == true
            };
        }

        settings.GlobalCooldownMs = globalCooldown;
        settings.MaxStrength = maxStrength;
        settings.Rules = rules;
        settings.Normalize();
        FillFields();
        return true;
    }

    static bool TryParse(TextBox box, string label, out int value)
    {
        if (int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return true;
        box.Focus();
        box.SelectAll();
        return false;
    }

    void SaveSettings()
    {
        if (!ReadFields(out string error)) { SetOutputStatus("未保存：" + error); return; }
        if (settings.Save(configPath, out error))
            SetOutputStatus("已保存输出规则。");
        else
            SetOutputStatus("保存失败：" + error);
    }

    void ResetDefaults()
    {
        var rules = OutputSettings.CreateDefaultRules();
        globalCooldownBox.Text = "1000";
        maxStrengthBox.Text = "30";
        for (int i = 0; i < ruleRows.Count && i < rules.Length; i++)
        {
            var rule = rules[i];
            var row = ruleRows[i];
            row.Enabled.IsChecked = rule.Enabled;
            row.Strength.Text = rule.Strength.ToString(CultureInfo.InvariantCulture);
            row.PerAmount.Text = rule.PerAmount.ToString(CultureInfo.InvariantCulture);
            row.TimeMs.Text = rule.TimeMs.ToString(CultureInfo.InvariantCulture);
            row.CooldownMs.Text = rule.CooldownMs.ToString(CultureInfo.InvariantCulture);
            row.PulseId.Text = rule.PulseId;
            row.Override.IsChecked = rule.Override;
        }
        SetOutputStatus("已填入默认值，点击「保存规则」后生效。");
    }

    void SetOutputStatus(string text) => outputStatus.Text = text;

    void Start()
    {
        try
        {
            receiver = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
            { ExclusiveAddressUse = true, Blocking = false };
            receiver.Bind(new IPEndPoint(IPAddress.Loopback, 43871));
            toggle.Content = "暂停接收";
            status.Text = "正在监听本机 · 请在游戏内按 F7，选择「郊狼」并开启事件转发";
            timer.Start();
        }
        catch (SocketException e) { Stop("监听失败 · " + e.SocketErrorCode); }
    }

    void Read(object? sender, EventArgs args)
    {
        if (receiver == null) return;
        try
        {
            for (int i = 0; i < 32 && receiver.Poll(0, SelectMode.SelectRead); i++)
            {
                int bytes = receiver.Receive(buffer);
                var fields = Encoding.ASCII.GetString(buffer, 0, bytes).Split('|');
                if (fields.Length != 3 || fields[0] != "AstralParty/1" ||
                    !int.TryParse(fields[1], out int kind) || kind < 1 || kind > Names.Length ||
                    !int.TryParse(fields[2], out int amount) || amount < 1) continue;
                HandleEvent(kind, amount);
            }
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock || e.SocketErrorCode == SocketError.MessageSize) { }
        catch (SocketException e) { Stop("接收中断 · " + e.SocketErrorCode); }
    }

    void HandleEvent(int kind, int amount)
    {
        string line = $"{DateTime.Now:HH:mm:ss}    {Names[kind - 1]}    × {amount}";
        records.Items.Insert(0, line);
        if (records.Items.Count > 100) records.Items.RemoveAt(100);
        status.Text = $"本机接收中 · 已收到 {++count} 条事件";

        if (outputOn.IsChecked != true) return;

        var request = evaluator.Take(kind, amount, Environment.TickCount64, out string skipped);
        if (request == null) return;
        var fire = request.Value;

        if (records.Items.Count > 0 && Equals(records.Items[0], line))
            records.Items[0] = line + $"    →    强度 {fire.Strength} / {fire.TimeMs} ms";

        _ = FireAsync(kind, amount, fire);
    }

    async Task FireAsync(int kind, int amount, FireRequest request)
    {
        string head = $"{DateTime.Now:HH:mm:ss}    {Names[kind - 1]} × {amount} → 强度 {request.Strength} / {request.TimeMs} ms";
        FireJson? result;
        try
        {
            result = await DGLab.Fire(request.Strength, request.TimeMs, request.Overrides, request.PulseId);
        }
        catch (Exception ex)
        {
            if (!disposed) Report(head + " · 输出异常：" + ex.Message);
            return;
        }
        if (disposed) return;
        if (result == null)
        {
            Report(head + " · 无响应：请确认控制器内置服务器已启动，并在控制器中连接设备。");
            return;
        }
        if (result.Status == 1)
        {
            int clients = result.SuccessClientIds?.Length ?? 0;
            string detail = clients > 0 ? $"已发送给 {clients} 个客户端" : "服务器已接受，但没有已连接的设备/客户端（0）";
            if (result.Warnings is { Count: > 0 }) detail += "；" + string.Join("；", result.Warnings.Select(w => w.Message));
            Report(head + " · " + detail);
            LogSafe(head + " · " + detail, false);
        }
        else
        {
            string detail = string.IsNullOrEmpty(result.Message) ? (result.Code ?? "未知错误") : $"{result.Code} {result.Message}";
            Report(head + " · 开火失败：" + detail);
            LogSafe(head + " · " + detail, true);
        }
    }

    static void LogSafe(string text, bool warning)
    {
        try
        {
            if (warning) DebugHub.Warning("吉星派对输出", text);
            else DebugHub.Log("吉星派对输出", text);
        }
        catch
        {
            // Logging is best effort: the controller log page needs a WPF Application.
        }
    }

    void Report(string text)
    {
        if (disposed) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => Report(text)));
            return;
        }
        outputRecords.Items.Insert(0, text);
        while (outputRecords.Items.Count > 50) outputRecords.Items.RemoveAt(50);
        outputStatus.Text = text;
    }

    void Stop(string text)
    {
        timer.Stop();
        receiver?.Dispose();
        receiver = null;
        toggle.Content = "开始接收";
        status.Text = text;
        if (outputOn.IsChecked == true) outputOn.IsChecked = false;
    }

    public void Dispose()
    {
        disposed = true;
        Stop("接收已关闭");
        timer.Tick -= Read;
    }
}
