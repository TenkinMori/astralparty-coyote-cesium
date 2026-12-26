using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstralPartyEvents;

/// <summary>One event kind's device-output rule.</summary>
public sealed class OutputRule
{
    public bool Enabled { get; set; }
    public int Strength { get; set; } = 10;
    public int PerAmount { get; set; }
    public int TimeMs { get; set; } = 2000;
    public int CooldownMs { get; set; } = 5000;
    public string PulseId { get; set; } = "";
    public bool Override { get; set; }
}

/// <summary>Settings persisted in output.json next to the module DLL.</summary>
public sealed class OutputSettings
{
    public const int KindCount = 7;
    public const int MaxApiStrength = 200;
    public const int MaxTimeMs = 30000;
    public const int MaxCooldownMs = 600000;

    public int GlobalCooldownMs { get; set; } = 1000;
    public int MaxStrength { get; set; } = 30;
    public OutputRule[] Rules { get; set; } = CreateDefaultRules();

    /// <summary>Master switch. Deliberately never persisted: it must be confirmed again after every controller start.</summary>
    [JsonIgnore]
    public bool Enabled { get; set; }

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static OutputRule[] CreateDefaultRules() => new[]
    {
        new OutputRule { Enabled = true,  Strength = 10, PerAmount = 2, TimeMs = 1500, CooldownMs = 3000 },
        new OutputRule { Enabled = true,  Strength = 30, PerAmount = 0, TimeMs = 5000, CooldownMs = 15000 },
        new OutputRule { Enabled = false, Strength = 10, PerAmount = 0, TimeMs = 2000, CooldownMs = 10000 },
        new OutputRule { Enabled = false, Strength = 10, PerAmount = 0, TimeMs = 2000, CooldownMs = 10000 },
        new OutputRule { Enabled = true,  Strength = 5,  PerAmount = 1, TimeMs = 1000, CooldownMs = 3000 },
        new OutputRule { Enabled = false, Strength = 5,  PerAmount = 0, TimeMs = 1000, CooldownMs = 5000 },
        new OutputRule { Enabled = false, Strength = 5,  PerAmount = 0, TimeMs = 1000, CooldownMs = 5000 },
    };

    /// <summary>Clamp edited/loaded values into ranges the controller and server accept.</summary>
    public void Normalize()
    {
        GlobalCooldownMs = Math.Clamp(GlobalCooldownMs, 0, MaxCooldownMs);
        MaxStrength = Math.Clamp(MaxStrength <= 0 ? 30 : MaxStrength, 1, MaxApiStrength);

        var fallback = CreateDefaultRules();
        var rules = new OutputRule[KindCount];
        for (int i = 0; i < KindCount; i++)
        {
            var rule = Rules != null && i < Rules.Length && Rules[i] != null ? Rules[i] : fallback[i];
            rule.Strength = Math.Clamp(rule.Strength, 0, MaxApiStrength);
            rule.PerAmount = Math.Clamp(rule.PerAmount, 0, MaxApiStrength);
            rule.TimeMs = Math.Clamp(rule.TimeMs, 1, MaxTimeMs);
            rule.CooldownMs = Math.Clamp(rule.CooldownMs, 0, MaxCooldownMs);
            rule.PulseId = (rule.PulseId ?? "").Trim();
            if (rule.PulseId.Length > 128) rule.PulseId = rule.PulseId.Substring(0, 128);
            rules[i] = rule;
        }
        Rules = rules;
    }

    public static OutputSettings Load(string path, out string error)
    {
        error = "";
        var settings = new OutputSettings();
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<OutputSettings>(File.ReadAllText(path), JsonOptions);
                if (loaded != null) settings = loaded;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            settings = new OutputSettings();
        }
        settings.Enabled = false;
        settings.Normalize();
        return settings;
    }

    public bool Save(string path, out string error)
    {
        try
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
            error = "";
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

public readonly struct FireRequest
{
    public FireRequest(int strength, int timeMs, bool overrides, string pulseId)
    {
        Strength = strength;
        TimeMs = timeMs;
        Overrides = overrides;
        PulseId = pulseId;
    }

    public int Strength { get; }
    public int TimeMs { get; }
    public bool Overrides { get; }
    public string PulseId { get; }
}

/// <summary>Pure rule evaluation: turns (event kind, amount) into the arguments for one DGLab.Fire call.</summary>
public sealed class OutputEvaluator
{
    readonly OutputSettings settings;
    readonly long[] lastKind = new long[OutputSettings.KindCount];
    long lastAny = long.MinValue;

    public OutputEvaluator(OutputSettings settings) => this.settings = settings;

    /// <summary>
    /// Returns a request when output should fire now. Cooldown timestamps are consumed here;
    /// events inside a cooldown window are dropped (never queued).
    /// </summary>
    public FireRequest? Take(int kind, int amount, long nowMs, out string skipped)
    {
        skipped = "";
        if (!settings.Enabled) { skipped = "off"; return null; }
        if (kind < 1 || kind > OutputSettings.KindCount) return null;
        var rule = settings.Rules[kind - 1];
        if (rule == null || !rule.Enabled) { skipped = "disabled"; return null; }

        if (rule.CooldownMs > 0 && lastKind[kind - 1] != long.MinValue && nowMs - lastKind[kind - 1] < rule.CooldownMs)
        { skipped = "cooldown"; return null; }
        if (settings.GlobalCooldownMs > 0 && lastAny != long.MinValue && nowMs - lastAny < settings.GlobalCooldownMs)
        { skipped = "cooldown"; return null; }

        int n = Math.Max(1, amount);
        long value = (long)rule.Strength + (long)(n - 1) * rule.PerAmount;
        int strength = (int)Math.Clamp(value, 0L, (long)settings.MaxStrength);
        if (strength <= 0) { skipped = "zero"; return null; }

        lastAny = nowMs;
        lastKind[kind - 1] = nowMs;
        return new FireRequest(strength, Math.Clamp(rule.TimeMs, 1, OutputSettings.MaxTimeMs), rule.Override, rule.PulseId ?? "");
    }

    public void ResetCooldowns()
    {
        lastAny = long.MinValue;
        Array.Fill(lastKind, long.MinValue);
    }
}
