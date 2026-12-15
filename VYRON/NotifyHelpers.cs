using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>v3.3 — Ícone do app desenhado em código (janela, bandeja), com bolinha vermelha quando há menções.</summary>
internal static class AppIcon
{
    [DllImport("user32.dll", EntryPoint = "DestroyIcon")] static extern bool DestroyIcon(IntPtr hIcon);

    static Icon? _plain, _alert;

    /// <summary>v3.9: quadrado escuro com o V da VYRON na cor do tema.</summary>
    public static Bitmap Draw(int size, bool alert)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size;
        ModernTheme.FillRound(g, Color.FromArgb(16, 17, 21), new RectangleF(0, 0, s - 1, s - 1), s * .22f);
        VyronLogo.DrawMark(g, new RectangleF(s * .1f, s * .12f, s * .8f, s * .76f));
        if (alert)
        {
            float d = s * .42f;
            using var ring = new SolidBrush(ModernTheme.Rail);
            g.FillEllipse(ring, s - d - 0.5f, s - d - 0.5f, d, d);
            using var red = new SolidBrush(ModernTheme.Red);
            g.FillEllipse(red, s - d + s * .05f, s - d + s * .05f, d - s * .1f - 1, d - s * .1f - 1);
        }
        return bmp;
    }

    /// <summary>v3.8: ícone do .exe (app.ico com 16–256 px), embutido no app — nítido em qualquer escala.</summary>
    static Icon? Embedded()
    {
        try
        {
            using var st = typeof(AppIcon).Assembly.GetManifestResourceStream("app.ico");
            return st == null ? null : new Icon(st);
        }
        catch { return null; }
    }

    /// <summary>Tamanho certo para a bandeja (16 px em 100%, 20/24/32 px com zoom do Windows).</summary>
    static Icon? _small;
    public static Icon Small()
    {
        if (_small != null) return _small;
        var src = Get();
        try { return _small = new Icon(src, SystemInformation.SmallIconSize); } catch { return _small = src; }
    }

    public static Icon Get(bool alert = false)
    {
        if (alert && _alert != null) return _alert;
        if (!alert && _plain != null) return _plain;
        if (!alert && ModernTheme.CurrentTheme == "red" && Embedded() is Icon e) return _plain = e;   // o .ico é vermelho; outros temas desenham na cor do tema
        using var bmp = Draw(32, alert);
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return alert ? (_alert = icon) : (_plain = icon);
    }

    /// <summary>v7.81: selo de chamada (16x16) no botão da barra de tarefas — fone verde (conectado), microfone cortado
    /// vermelho (mutado), fone vermelho (ensurdecido) ou tela roxa (transmitindo); bolinha vermelha = há menções.</summary>
    public static Icon CallBadge(CallBadgeKind kind, bool mentions)
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            var back = kind switch
            {
                CallBadgeKind.Muted or CallBadgeKind.Deafened => Color.FromArgb(218, 55, 60),
                CallBadgeKind.Live => Color.FromArgb(124, 77, 255),
                _ => Color.FromArgb(35, 165, 90),
            };
            using (var b = new SolidBrush(back)) g.FillEllipse(b, 0, 0, 15, 15);
            var glyph = kind switch
            {
                CallBadgeKind.Muted => ModernTheme.Glyph.MicOff,
                CallBadgeKind.Live => ModernTheme.Glyph.Screen,
                _ => ModernTheme.Glyph.Headphone,
            };
            using var f = new Font(ModernTheme.IconFamily, 6.5f, FontStyle.Regular, GraphicsUnit.Point);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph, f, Brushes.White, new RectangleF(0, 0.5f, 16, 16), sf);
            if (mentions)
            {
                using var ring = new SolidBrush(Color.FromArgb(16, 17, 21));
                g.FillEllipse(ring, 9.5f, -0.5f, 7, 7);
                using var red = new SolidBrush(ModernTheme.Red);
                g.FillEllipse(red, 10.5f, 0.5f, 5, 5);
            }
        }
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }

    /// <summary>v7.81: ícone de um glifo (para os botões da miniatura na barra de tarefas).</summary>
    public static Icon GlyphIcon(string glyph, Color color, int size = 20)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using var f = new Font(ModernTheme.IconFamily, size * 0.52f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var br = new SolidBrush(color);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph, f, br, new RectangleF(0, 0, size, size), sf);
        }
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }

    /// <summary>Selo 16x16 com o número de menções para sobrepor ao botão da barra de tarefas.</summary>
    public static Icon Badge(int count)
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using var red = new SolidBrush(ModernTheme.Red);
            g.FillEllipse(red, 0, 0, 15, 15);
            var text = count > 9 ? "9+" : count.ToString();
            using var f = new Font("Segoe UI", count > 9 ? 6.5f : 8f, FontStyle.Bold, GraphicsUnit.Point);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, f, Brushes.White, new RectangleF(0, 0.5f, 16, 16), sf);
        }
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }
}

/// <summary>v7.81 — tipo do selo de chamada no botão da barra de tarefas.</summary>
internal enum CallBadgeKind { Connected, Muted, Deafened, Live }

/// <summary>v3.3 — Piscar o botão da barra de tarefas e mostrar o número de menções sobre ele (ITaskbarList3).</summary>
/// <remarks>v3.6: interface COM e estruturas nativas — excluídas da ofuscação.</remarks>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
internal static class TaskbarAttention
{
    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
    [DllImport("user32.dll", EntryPoint = "FlashWindowEx")] static extern bool FlashWindowEx(ref FLASHWINFO pwfi);
    const uint FLASHW_STOP = 0, FLASHW_TRAY = 2, FLASHW_TIMERNOFG = 12;

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList3
    {
        // ITaskbarList
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        // ITaskbarList2
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);
        // ITaskbarList3
        void SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        void SetProgressState(IntPtr hwnd, int tbpFlags);
        void RegisterTab(IntPtr hwndTab, IntPtr hwndMDI);
        void UnregisterTab(IntPtr hwndTab);
        void SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        void SetTabActive(IntPtr hwndTab, IntPtr hwndMDI, uint dwReserved);
        void ThumbBarAddButtons(IntPtr hwnd, uint cButtons, IntPtr pButton);
        void ThumbBarUpdateButtons(IntPtr hwnd, uint cButtons, IntPtr pButton);
        void ThumbBarSetImageList(IntPtr hwnd, IntPtr himl);
        void SetOverlayIcon(IntPtr hwnd, IntPtr hIcon, [MarshalAs(UnmanagedType.LPWStr)] string? pszDescription);
        void SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string? pszTip);   // v7.81
    }

    // v7.81: botões na miniatura (passar o mouse no ícone da barra de tarefas)
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct THUMBBUTTON
    {
        public uint dwMask; public uint iId; public uint iBitmap; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szTip;
        public uint dwFlags;
    }
    const uint THB_ICON = 2, THB_TOOLTIP = 4, THB_FLAGS = 8, THBF_ENABLED = 0, THBF_HIDDEN = 8;
    public const int THBN_CLICKED = 0x1800;
    public const uint ThumbMic = 1, ThumbDeafen = 2, ThumbLeave = 3;

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
    class TaskbarListClass { }

    static ITaskbarList3? _list;
    static bool _failed;
    static string _lastBadge = "";
    static string? _lastTip;
    static readonly HashSet<IntPtr> _thumbAdded = new();
    static string _lastThumb = "";

    static ITaskbarList3? List()
    {
        if (_list != null || _failed) return _list;
        try { var l = (ITaskbarList3)new TaskbarListClass(); l.HrInit(); _list = l; }
        catch { _failed = true; }
        return _list;
    }

    public static void Flash(Form form)
    {
        if (!form.IsHandleCreated) return;
        var info = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = form.Handle, dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG, uCount = 2, dwTimeout = 0 };
        try { FlashWindowEx(ref info); } catch { }
    }

    public static void StopFlash(Form form)
    {
        if (!form.IsHandleCreated) return;
        var info = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = form.Handle, dwFlags = FLASHW_STOP };
        try { FlashWindowEx(ref info); } catch { }
    }

    /// <summary>Número de menções sobre o ícone da barra de tarefas (0 remove).
    /// v7.81: em chamada, o selo é o da chamada (com bolinha vermelha se houver menções).</summary>
    public static void SetBadge(Form form, int count, CallBadgeKind? call = null, string? callText = null)
    {
        if (!form.IsHandleCreated || !form.Visible) return;
        var key = call is CallBadgeKind k ? $"call:{k}:{count > 0}:{callText}" : $"n:{count}";
        if (key == _lastBadge) return;
        var list = List(); if (list == null) return;
        try
        {
            if (call is CallBadgeKind kind) { using var icon = AppIcon.CallBadge(kind, count > 0); list.SetOverlayIcon(form.Handle, icon.Handle, callText ?? "Em chamada"); }
            else if (count <= 0) list.SetOverlayIcon(form.Handle, IntPtr.Zero, null);
            else { using var icon = AppIcon.Badge(count); list.SetOverlayIcon(form.Handle, icon.Handle, $"{count} menções não lidas"); }
            _lastBadge = key;
        }
        catch { /* barra de tarefas indisponível (ex.: Explorer reiniciando) */ }
    }

    /// <summary>v7.81: texto ao passar o mouse na miniatura da janela (null = o título da janela).</summary>
    public static void SetTooltip(Form form, string? tip)
    {
        if (!form.IsHandleCreated || tip == _lastTip) return;
        var list = List(); if (list == null) return;
        try { list.SetThumbnailTooltip(form.Handle, tip); _lastTip = tip; } catch { }
    }

    /// <summary>A janela foi escondida/mostrada: o selo precisa ser aplicado de novo.</summary>
    public static void Invalidate() { _lastBadge = ""; _lastTip = null; _lastThumb = ""; }

    static Icon? _icMic, _icMicOff, _icHead, _icHeadOff, _icLeave;

    /// <summary>v7.81: o Windows criou (ou recriou) o botão da janela na barra de tarefas — os botões da miniatura
    /// só podem ser adicionados depois disso, uma vez por botão. Ficam escondidos fora de chamada.</summary>
    public static void OnTaskbarButtonCreated(Form form)
    {
        _thumbAdded.Remove(form.Handle);
        Invalidate();
    }

    /// <summary>v7.81: mostra/atualiza (inCall) ou esconde os botões de microfone, fone e sair na miniatura.</summary>
    public static void SetThumbButtons(Form form, bool inCall, bool micOff, bool deafened)
    {
        if (!form.IsHandleCreated || !form.Visible) return;
        var key = $"{inCall}:{micOff}:{deafened}";
        bool added = _thumbAdded.Contains(form.Handle);
        if (added && key == _lastThumb) return;
        if (!added && !inCall) return;   // só cria quando precisa
        var list = List(); if (list == null) return;
        _icMic ??= AppIcon.GlyphIcon(ModernTheme.Glyph.Mic, Color.White);
        _icMicOff ??= AppIcon.GlyphIcon(ModernTheme.Glyph.MicOff, Color.FromArgb(240, 80, 85));
        _icHead ??= AppIcon.GlyphIcon(ModernTheme.Glyph.Headphone, Color.White);
        _icHeadOff ??= AppIcon.GlyphIcon(ModernTheme.Glyph.Headphone, Color.FromArgb(240, 80, 85));
        _icLeave ??= AppIcon.GlyphIcon(ModernTheme.Glyph.HangUp, Color.FromArgb(240, 80, 85));
        uint flags = inCall ? THBF_ENABLED : THBF_HIDDEN;
        var buttons = new[]
        {
            new THUMBBUTTON { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = ThumbMic, hIcon = (micOff ? _icMicOff : _icMic).Handle, szTip = micOff ? "Ativar microfone" : "Silenciar microfone", dwFlags = flags },
            new THUMBBUTTON { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = ThumbDeafen, hIcon = (deafened ? _icHeadOff : _icHead).Handle, szTip = deafened ? "Voltar a ouvir" : "Ensurdecer", dwFlags = flags },
            new THUMBBUTTON { dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS, iId = ThumbLeave, hIcon = _icLeave.Handle, szTip = "Sair da chamada", dwFlags = flags },
        };
        int size = Marshal.SizeOf<THUMBBUTTON>();
        var mem = Marshal.AllocHGlobal(size * buttons.Length);
        try
        {
            for (int i = 0; i < buttons.Length; i++) Marshal.StructureToPtr(buttons[i], mem + i * size, false);
            if (added) list.ThumbBarUpdateButtons(form.Handle, (uint)buttons.Length, mem);
            else { list.ThumbBarAddButtons(form.Handle, (uint)buttons.Length, mem); _thumbAdded.Add(form.Handle); }
            _lastThumb = key;
        }
        catch { }
        finally
        {
            for (int i = 0; i < buttons.Length; i++) Marshal.DestroyStructure<THUMBBUTTON>(mem + i * size);
            Marshal.FreeHGlobal(mem);
        }
    }

    // ── progresso de upload no botão da barra de tarefas ───────
    public static void SetProgress(Form form, int percent)
    {
        if (!form.IsHandleCreated) return;
        var list = List(); if (list == null) return;
        try
        {
            if (percent < 0 || percent >= 100) list.SetProgressState(form.Handle, 0);   // TBPF_NOPROGRESS
            else { list.SetProgressState(form.Handle, 2); list.SetProgressValue(form.Handle, (ulong)percent, 100); } // TBPF_NORMAL
        }
        catch { }
    }
}

/// <summary>v3.3 — Som curto de notificação (gerado em memória, sem arquivos .wav no projeto).</summary>
internal static class NotifySound
{
    static SoundPlayer? _player;
    static DateTime _last = DateTime.MinValue;

    /// <summary>v6.22: slot = som escolhido no painel ("notify", "dm" ou "voiceAlert"); sem som do painel, o tom de antes.</summary>
    public static void Play(string slot = "notify")
    {
        if ((DateTime.UtcNow - _last).TotalMilliseconds < 700) return; // várias mensagens juntas: um som só
        _last = DateTime.UtcNow;
        if (SoundBank.Play(slot)) return;
        try
        {
            if (_player == null) { _player = new SoundPlayer(new MemoryStream(Wave())); _player.Load(); }
            _player.Play();
        }
        catch { }
    }

    /// <summary>Dois tons rápidos (Mi6 → Lá6) com decaimento, 16-bit mono 44,1 kHz.</summary>
    static byte[] Wave()
    {
        const int rate = 44100;
        var tones = new[] { (Hz: 1318.5, Sec: 0.085), (Hz: 1760.0, Sec: 0.16) };
        int total = tones.Sum(t => (int)(t.Sec * rate));
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8.ToArray()); w.Write(36 + total * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(total * 2);
            foreach (var (hz, sec) in tones)
            {
                int n = (int)(sec * rate);
                for (int i = 0; i < n; i++)
                {
                    double t = i / (double)rate;
                    double env = Math.Min(1, i / (rate * 0.004)) * Math.Exp(-t * 18);
                    double v = Math.Sin(2 * Math.PI * hz * t) * 0.8 + Math.Sin(4 * Math.PI * hz * t) * 0.2;
                    w.Write((short)(v * env * 0.32 * short.MaxValue));
                }
            }
        }
        return ms.ToArray();
    }
}

/// <summary>
/// v5.3 — Sons das salas de voz (gerados em memória): alguém entrou / saiu da sua sala, e você conectou / desconectou.
/// Entrar = dois tons subindo; sair = dois tons descendo. Não toca com o fone desligado (ensurdecido).
/// </summary>
internal static class VoiceSounds
{
    static SoundPlayer? _join, _leave;
    static DateTime _lastJoin = DateTime.MinValue, _lastLeave = DateTime.MinValue;

    /// <summary>v6.22: slot = "selfJoin" (você entrou) ou "otherJoin" (alguém entrou na sua sala) — som do painel.</summary>
    public static void Join(string slot = "selfJoin") => Play(ref _join, ref _lastJoin, new[] { (587.33, 0.075), (880.0, 0.17) }, slot);
    public static void Leave(string slot = "selfLeave") => Play(ref _leave, ref _lastLeave, new[] { (880.0, 0.075), (523.25, 0.17) }, slot);

    static void Play(ref SoundPlayer? player, ref DateTime last, (double Hz, double Sec)[] tones, string slot)
    {
        if (!AppSettings.Current.VoiceRoomSounds) return;
        if ((DateTime.UtcNow - last).TotalMilliseconds < 400) return;   // várias pessoas de uma vez: um som só
        last = DateTime.UtcNow;   // um som novo de outro tipo interrompe o anterior (trocar de sala: "saiu" e logo "entrou")
        if (SoundBank.Play(slot)) return;
        try
        {
            if (player == null) { player = new SoundPlayer(new MemoryStream(Wave(tones))); player.Load(); }
            player.Play();
        }
        catch { }
    }

    /// <summary>Tons suaves (seno + um pouco de harmônico) com ataque curto e decaimento, 16-bit mono 44,1 kHz.</summary>
    static byte[] Wave((double Hz, double Sec)[] tones)
    {
        const int rate = 44100;
        int total = tones.Sum(t => (int)(t.Sec * rate));
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8.ToArray()); w.Write(36 + total * 2); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(total * 2);
            foreach (var (hz, sec) in tones)
            {
                int n = (int)(sec * rate);
                for (int i = 0; i < n; i++)
                {
                    double t = i / (double)rate;
                    double env = Math.Min(1, i / (rate * 0.006)) * Math.Exp(-t * 11) * Math.Min(1, (n - i) / (rate * 0.01));
                    double v = Math.Sin(2 * Math.PI * hz * t) * 0.85 + Math.Sin(4 * Math.PI * hz * t) * 0.15;
                    w.Write((short)(v * env * 0.28 * short.MaxValue));
                }
            }
        }
        return ms.ToArray();
    }
}
