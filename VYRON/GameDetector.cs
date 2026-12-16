using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Vyron;

/// <summary>Jogo aberto agora: nome para mostrar e ícone (PNG 32×32 em base64).</summary>
internal sealed record GameInfo(string Name, string IconPng, string Path);

/// <summary>
/// v5.1 — Descobre o jogo que você está jogando (a cada 15 s, só olhando as janelas abertas — não lê nada do jogo).
/// Reconhece uma lista de jogos conhecidos e qualquer programa com janela instalado pelas lojas de jogos
/// (Steam, Epic, Riot, Xbox, GOG, Ubisoft, EA, Rockstar, Battle.net). Launchers, instaladores e anti-cheat ficam de fora.
/// </summary>
internal static class GameDetector
{
    public static event Action<GameInfo?>? Changed;
    public static GameInfo? Current { get; private set; }

    static System.Threading.Timer? _timer;
    static SynchronizationContext? _ui;
    static int _busy;
    static readonly Dictionary<string, string> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public static void Start()
    {
        if (_timer != null) return;
        _ui = SynchronizationContext.Current;
        _timer = new System.Threading.Timer(_ => Scan(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(15));
    }

    public static void Stop() { _timer?.Dispose(); _timer = null; }

    // ── jogos conhecidos (nome do .exe sem extensão → nome bonito) ──
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["League of Legends"] = "League of Legends", ["VALORANT-Win64-Shipping"] = "VALORANT", ["cs2"] = "Counter-Strike 2",
        ["csgo"] = "Counter-Strike: Global Offensive", ["dota2"] = "Dota 2", ["FortniteClient-Win64-Shipping"] = "Fortnite",
        ["r5apex"] = "Apex Legends", ["r5apex_dx12"] = "Apex Legends", ["GTA5"] = "Grand Theft Auto V", ["GTA5_Enhanced"] = "Grand Theft Auto V",
        ["RDR2"] = "Red Dead Redemption 2", ["RobloxPlayerBeta"] = "Roblox", ["Minecraft.Windows"] = "Minecraft",
        ["TslGame"] = "PUBG: BATTLEGROUNDS", ["RocketLeague"] = "Rocket League", ["Overwatch"] = "Overwatch 2", ["cod"] = "Call of Duty",
        ["RainbowSix"] = "Rainbow Six Siege", ["RainbowSix_Vulkan"] = "Rainbow Six Siege", ["GenshinImpact"] = "Genshin Impact",
        ["YuanShen"] = "Genshin Impact", ["StarRail"] = "Honkai: Star Rail", ["ZenlessZoneZero"] = "Zenless Zone Zero",
        ["eldenring"] = "Elden Ring", ["witcher3"] = "The Witcher 3", ["Cyberpunk2077"] = "Cyberpunk 2077", ["RustClient"] = "Rust",
        ["DeadByDaylight-Win64-Shipping"] = "Dead by Daylight", ["Marvel-Win64-Shipping"] = "Marvel Rivals", ["Wow"] = "World of Warcraft",
        ["Hearthstone"] = "Hearthstone", ["Diablo IV"] = "Diablo IV", ["LOSTARK"] = "Lost Ark", ["PathOfExile"] = "Path of Exile",
        ["PathOfExile_x64"] = "Path of Exile", ["PathOfExileSteam"] = "Path of Exile", ["Terraria"] = "Terraria",
        ["Stardew Valley"] = "Stardew Valley", ["Among Us"] = "Among Us", ["FallGuys_client"] = "Fall Guys",
        ["Palworld-Win64-Shipping"] = "Palworld", ["helldivers2"] = "HELLDIVERS 2", ["bf2042"] = "Battlefield 2042", ["destiny2"] = "Destiny 2",
        ["Warframe.x64"] = "Warframe", ["SoTGame"] = "Sea of Thieves", ["ForzaHorizon5"] = "Forza Horizon 5", ["ForzaHorizon4"] = "Forza Horizon 4",
        ["SonsOfTheForest"] = "Sons of the Forest", ["Lethal Company"] = "Lethal Company", ["Phasmophobia"] = "Phasmophobia",
        ["valheim"] = "Valheim", ["7DaysToDie"] = "7 Days to Die", ["DayZ_x64"] = "DayZ", ["EscapeFromTarkov"] = "Escape from Tarkov",
        ["bg3"] = "Baldur's Gate 3", ["bg3_dx11"] = "Baldur's Gate 3", ["eFootball"] = "eFootball", ["FC25"] = "EA SPORTS FC 25",
        ["FC26"] = "EA SPORTS FC 26", ["FC24"] = "EA SPORTS FC 24", ["Tibia"] = "Tibia", ["client_tibia"] = "Tibia",
        ["MonsterHunterWilds"] = "Monster Hunter Wilds", ["MonsterHunterWorld"] = "Monster Hunter: World", ["Hades2"] = "Hades II",
        ["Hades"] = "Hades", ["hollow_knight"] = "Hollow Knight", ["deadlock"] = "Deadlock", ["TheFinals"] = "THE FINALS",
        ["NarakaBladepoint"] = "NARAKA: BLADEPOINT", ["WorldOfTanks"] = "World of Tanks",
        ["WorldOfWarships"] = "World of Warships", ["PointBlank"] = "Point Blank", ["CrossFire"] = "CrossFire", ["Brawlhalla"] = "Brawlhalla",
        ["Paladins"] = "Paladins", ["SMITE2-Win64-Shipping"] = "SMITE 2", ["Wuthering Waves"] = "Wuthering Waves",
    };

    // lojas de jogos: qualquer programa com janela instalado aqui é um jogo
    static readonly string[] Libraries =
    {
        @"\steamapps\common\", @"\epic games\", @"\riot games\", @"\xboxgames\", @"\gog games\", @"\gog galaxy\games\",
        @"\ubisoft game launcher\games\", @"\ea games\", @"\electronic arts\", @"\rockstar games\", @"\roblox\versions\",
        @"\battle.net\games\", @"\steamlibrary\", @"\amazon games\library\", @"\itch\apps\",
    };

    // dentro das lojas, mas não são jogos
    static readonly string[] NotGames =
    {
        "launcher", "crash", "report", "setup", "install", "unins", "redist", "dxsetup", "easyanticheat", "beservice", "battleye",
        "helper", "updater", "update", "service", "bootstrap", "prereq", "anticheat", "vanguard", "cefprocess", "overlay", "webview",
        "riotclient", "epicgames", "steamwebhelper", "editor", "config", "settings", "benchmark", "dedicated", "server",
        "wallpaper", "obs", "vrmonitor", "vrserver", "vrcompositor", "vrdashboard", "steamvr", "soundpad", "voicemod", "afterburner", "rtss", "fpsmonitor", "streamlabs",
    };

    static readonly string[] GenericNames = { "", "unity", "unrealgame", "bootstrappackagedgame", "game", "launcher", "application", "client" };

    static void Scan()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            GameInfo? found = null;
            if (AppSettings.Current.ShowGameActivity)
            {
                var foreground = GetForegroundWindow();
                uint fgPid = 0; if (foreground != IntPtr.Zero) GetWindowThreadProcessId(foreground, out fgPid);
                var candidates = new List<(int Pid, string Path, string Title)>();
                foreach (var (pid, title) in WindowedProcesses())
                {
                    if (pid == Environment.ProcessId) continue;
                    var path = ImagePath(pid);
                    if (path != null) candidates.Add((pid, path, title));
                }
                // fica no jogo atual enquanto ele estiver aberto; senão o da janela em primeiro plano; senão o primeiro
                var games = candidates.Select(c => (c.Pid, c.Path, Name: GameName(c.Path, c.Title))).Where(c => c.Name != null).ToList();
                var pick = games.FirstOrDefault(c => Current != null && c.Path.Equals(Current.Path, StringComparison.OrdinalIgnoreCase));
                if (pick.Name == null) pick = games.FirstOrDefault(c => c.Pid == fgPid);
                if (pick.Name == null) pick = games.FirstOrDefault();
                if (pick.Name != null) found = new GameInfo(pick.Name, IconOf(pick.Path), pick.Path);
            }
            if (found?.Path == Current?.Path && found?.Name == Current?.Name) return;
            Current = found;
            if (_ui != null) _ui.Post(_ => Changed?.Invoke(found), null); else Changed?.Invoke(found);
        }
        catch { }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>Atualiza na hora (ex.: ligou/desligou a opção nas Configurações).</summary>
    public static void Rescan() => ThreadPool.QueueUserWorkItem(_ => Scan());

    static readonly Dictionary<string, string?> NameCache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>v7.89: guarda o resultado por caminho do .exe (antes lia a versão do arquivo no disco a cada 15 s por janela).
    /// O Minecraft (javaw) depende do título da janela, então não entra na memória.</summary>
    static string? GameName(string path, string title)
    {
        if (Path.GetFileNameWithoutExtension(path).Equals("javaw", StringComparison.OrdinalIgnoreCase)) return GameNameUncached(path, title);
        lock (NameCache)
            if (NameCache.TryGetValue(path, out var hit)) return hit;
        var name = GameNameUncached(path, title);
        lock (NameCache) { if (NameCache.Count > 500) NameCache.Clear(); NameCache[path] = name; }
        return name;
    }

    static string? GameNameUncached(string path, string title)
    {
        var exe = Path.GetFileNameWithoutExtension(path);
        if (Known.TryGetValue(exe, out var known)) return known;
        if (exe.Equals("javaw", StringComparison.OrdinalIgnoreCase) && title.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase)) return "Minecraft";
        var lower = path.ToLowerInvariant();
        var lib = Libraries.FirstOrDefault(l => lower.Contains(l));
        if (lib == null) return null;
        var exeLower = exe.ToLowerInvariant();
        if (NotGames.Any(n => exeLower.Contains(n))) return null;
        if (exeLower is "steam" or "galaxyclient" or "ubisoftconnect" or "eadesktop" or "battle.net" or "rockstarlauncher") return null;

        // nome: descrição do .exe → pasta do jogo na loja → nome do .exe
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            foreach (var n in new[] { v.ProductName, v.FileDescription })
                if (!string.IsNullOrWhiteSpace(n) && !GenericNames.Contains(n.Trim().ToLowerInvariant()) && n.Length <= 64) return n.Trim();
        }
        catch { }
        var i = lower.IndexOf(lib, StringComparison.Ordinal) + lib.Length;
        var rest = path[i..];
        var folder = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(folder) && folder.Length <= 64 && !folder.Contains('.')) return folder;
        return exe;
    }

    static string IconOf(string path)
    {
        lock (IconCache)
            if (IconCache.TryGetValue(path, out var cached)) return cached;
        string b64 = "";
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon != null)
            {
                using var src = icon.ToBitmap();
                using var bmp = new Bitmap(32, 32);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, 32, 32);
                }
                using var ms = new MemoryStream();
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                if (ms.Length <= 12000) b64 = Convert.ToBase64String(ms.ToArray());
            }
        }
        catch { }
        lock (IconCache) IconCache[path] = b64;
        return b64;
    }

    // ── Windows ────────────────────────────────────────────────
    static List<(int Pid, string Title)> WindowedProcesses()
    {
        var seen = new Dictionary<int, string>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == 0 || seen.ContainsKey((int)pid)) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            seen[(int)pid] = sb.ToString();
            return true;
        }, IntPtr.Zero);
        return seen.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    static string? ImagePath(int pid)
    {
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024); int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}

/// <summary>v5.1 — Quem está jogando o quê (todas as pessoas que o app conhece) e os ícones já decodificados.</summary>
internal static class Activities
{
    public sealed record Entry(string Name, Image? Icon);
    static readonly Dictionary<int, Entry> Map = new();
    public static event Action? Changed;

    public static Entry? Of(int userId) => Map.TryGetValue(userId, out var e) ? e : null;

    public static void Set(int userId, string? name, string? iconB64)
    {
        if (Map.TryGetValue(userId, out var old)) { Map.Remove(userId); old.Icon?.Dispose(); }
        if (!string.IsNullOrWhiteSpace(name)) Map[userId] = new Entry(name.Trim(), Decode(iconB64));
        Changed?.Invoke();
    }

    public static void Clear() { foreach (var e in Map.Values) e.Icon?.Dispose(); Map.Clear(); Changed?.Invoke(); }

    static Image? Decode(string? b64)
    {
        if (string.IsNullOrEmpty(b64) || b64.Length > 16384) return null;
        try { using var ms = new MemoryStream(Convert.FromBase64String(b64)); using var img = Image.FromStream(ms); return new Bitmap(img); }
        catch { return null; }
    }

    /// <summary>Desenha o ícone do jogo (ou um controle de videogame se o jogo não tiver ícone).</summary>
    public static void DrawIcon(Graphics g, Entry e, Rectangle r)
    {
        if (e.Icon != null)
        {
            var old = g.InterpolationMode;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(e.Icon, r);
            g.InterpolationMode = old;
        }
        else ModernTheme.DrawCenter(g, ModernTheme.Glyph.Game, ModernTheme.Icon(Math.Max(7f, r.Height * 0.6f)), r, ModernTheme.Green);
    }
}
