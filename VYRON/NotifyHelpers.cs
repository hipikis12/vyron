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
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
    class TaskbarListClass { }

    static ITaskbarList3? _list;
    static bool _failed;
    static int _lastCount = -1;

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

    /// <summary>Número de menções sobre o ícone da barra de tarefas (0 remove).</summary>
    public static void SetBadge(Form form, int count)
    {
        if (!form.IsHandleCreated || !form.Visible || count == _lastCount) return;
        var list = List(); if (list == null) return;
        try
        {
            if (count <= 0) list.SetOverlayIcon(form.Handle, IntPtr.Zero, null);
            else { using var icon = AppIcon.Badge(count); list.SetOverlayIcon(form.Handle, icon.Handle, $"{count} menções não lidas"); }
            _lastCount = count;
        }
        catch { /* barra de tarefas indisponível (ex.: Explorer reiniciando) */ }
    }

    /// <summary>A janela foi escondida/mostrada: o selo precisa ser aplicado de novo.</summary>
    public static void Invalidate() => _lastCount = -1;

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
