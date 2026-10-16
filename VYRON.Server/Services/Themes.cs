using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Vyron.Server.Services;

/// <summary>
/// v6.1 — Visual Premium: a pessoa troca as cores e a fonte do app e da web (o mesmo visual nos dois).
/// O servidor guarda o tema (User.ThemeJson), confere o plano e valida tudo: só cores #rrggbb conhecidas,
/// fonte de uma lista e contraste mínimo entre texto e fundo (para ninguém ficar com a tela ilegível).
/// As outras cores (hover, seleção, divisórias...) são derivadas destas no app e na web, com a mesma conta.
/// </summary>
public sealed record ThemeColors(
    string Bg, string Panel, string Rail, string Input,
    string Text, string TextNormal, string Muted, string Accent, string Link);

public sealed record UserTheme(string Preset, ThemeColors Colors, string Font = "");

public sealed record ThemePreset(string Id, string Name, string Subtitle, ThemeColors Colors, string Font = "");

public static class ThemeCatalog
{
    public static readonly ThemePreset[] Presets =
    {
        new("vyron",    "VYRON",       "Escuro original",   new("#15161b", "#111216", "#0a0b0e", "#1e1f25", "#f2f3f5", "#dbdee1", "#8e939e", "#e5222e", "#00a8fc")),
        new("midnight", "Meia-noite",  "Azul profundo",     new("#0f172a", "#0b1222", "#060b16", "#1a2338", "#f1f5f9", "#cbd5e1", "#7c8ba1", "#3b82f6", "#60a5fa")),
        new("neon",     "Neon",        "Cyberpunk",         new("#120b1e", "#0d0716", "#07040d", "#1e1430", "#fbf5ff", "#e2d6f3", "#9783b3", "#ff2bd6", "#22d3ee"), "Bahnschrift"),
        new("forest",   "Floresta",    "Verde escuro",      new("#111a15", "#0d1510", "#08100b", "#1a261f", "#eef6f0", "#cfe0d4", "#7f9887", "#22c55e", "#4ade80")),
        new("ocean",    "Oceano",      "Azul-petróleo",     new("#0b1b22", "#08151b", "#050f13", "#12272f", "#ecfeff", "#c7e3e8", "#6f9aa3", "#06b6d4", "#67e8f9")),
        new("coffee",   "Café",        "Tons quentes",      new("#1c1714", "#171210", "#0f0c0a", "#2a221d", "#f7efe8", "#e3d5c8", "#a08c7c", "#d97706", "#f59e0b"), "Georgia"),
        new("oled",     "OLED",        "Preto total",       new("#000000", "#000000", "#000000", "#141414", "#ffffff", "#e5e5e5", "#8a8a8a", "#f5f5f5", "#7cc4ff")),
        new("light",    "Claro",       "Fundo branco",      new("#f7f7f9", "#eeeff2", "#e2e4e9", "#ffffff", "#111318", "#2b2f36", "#6b7280", "#e5222e", "#0b6bcb")),
        new("sakura",   "Sakura",      "Claro rosado",      new("#fff7fa", "#fcebf1", "#f6dce6", "#ffffff", "#2a1520", "#4a2a38", "#9a6f82", "#e0457b", "#c2185b")),
    };

    /// <summary>Fontes que existem no Windows (o app usa direto; a web cai para a fonte do sistema se não tiver).</summary>
    public static readonly string[] Fonts = { "", "Segoe UI", "Bahnschrift", "Trebuchet MS", "Verdana", "Georgia", "Consolas", "Comic Sans MS" };

    static readonly Regex Hex = new("^#[0-9a-f]{6}$", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    public static string Serialize(UserTheme t) => JsonSerializer.Serialize(t, Json);

    public static UserTheme? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { var t = JsonSerializer.Deserialize<UserTheme>(json, Json); return t != null && Validate(t, out _) is { } ok ? ok : null; }
        catch { return null; }
    }

    /// <summary>Confere e normaliza o tema. Devolve null (com o motivo) se algo estiver fora do permitido.</summary>
    public static UserTheme? Validate(UserTheme? t, out string error)
    {
        error = "";
        if (t?.Colors == null) { error = "Tema vazio."; return null; }
        string? N(string? v) { v = (v ?? "").Trim().ToLowerInvariant(); return Hex.IsMatch(v) ? v : null; }
        var c = t.Colors;
        var vals = new[] { N(c.Bg), N(c.Panel), N(c.Rail), N(c.Input), N(c.Text), N(c.TextNormal), N(c.Muted), N(c.Accent), N(c.Link) };
        if (vals.Any(v => v == null)) { error = "Cores inválidas (use o formato #rrggbb)."; return null; }
        var colors = new ThemeColors(vals[0]!, vals[1]!, vals[2]!, vals[3]!, vals[4]!, vals[5]!, vals[6]!, vals[7]!, vals[8]!);
        var font = (t.Font ?? "").Trim();
        if (!Fonts.Contains(font)) { error = "Fonte não disponível."; return null; }
        var preset = Presets.Any(p => p.Id == t.Preset) ? t.Preset : "custom";
        // legibilidade: texto sobre o fundo do chat, das colunas e da caixa de mensagem
        foreach (var (fg, bg, min, what) in new[]
        {
            (colors.Text, colors.Bg, 4.5, "títulos"), (colors.TextNormal, colors.Bg, 4.5, "texto"), (colors.TextNormal, colors.Panel, 3.5, "texto das colunas"),
            (colors.TextNormal, colors.Input, 3.5, "texto da caixa de mensagem"), (colors.Muted, colors.Bg, 2.2, "texto secundário")
        })
            if (Contrast(fg, bg) < min) { error = $"Pouco contraste no {what} — escolha cores mais diferentes entre texto e fundo."; return null; }
        return new UserTheme(preset, colors, font);
    }

    static double Lum(string hex)
    {
        double Ch(int i) { var v = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * Ch(1) + 0.7152 * Ch(3) + 0.0722 * Ch(5);
    }

    public static double Contrast(string a, string b)
    {
        double la = Lum(a), lb = Lum(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
