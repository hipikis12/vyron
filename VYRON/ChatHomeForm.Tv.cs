using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v6.23/v6.24 — Canal de TV. A TV (listas, capas, categorias) fica na área central, no lugar do chat; o botão no
/// cabeçalho alterna entre a TV e o chat do canal. Assistir abre o player em tela cheia numa janela própria, que dá
/// para transmitir na sala de voz em que você está.
/// </summary>
public sealed partial class ChatHomeForm
{
    readonly Dictionary<int, TvPanel> _tvPanels = new();
    TvPanel? _tvShown;
    bool _tvInit;

    static bool IsTv(ChannelItem c) => c.Type.Equals("Tv", StringComparison.OrdinalIgnoreCase);

    void InitTv()
    {
        if (_tvInit) return;
        _tvInit = true;
        TvPlayerHost.Instance.Attach(this);
        FormClosed += (_, _) => TvPlayerHost.Instance.Quit();
        _header.TvToggle.Click += (_, _) =>
        {
            if (_textChannel == null || !IsTv(_textChannel)) return;
            if (_surface == Surface.Tv) ShowTextSurface(); else OpenTv(_textChannel);
        };
    }

    /// <summary>Mostra a TV do canal na área central (o chat do canal continua aberto por trás).</summary>
    void OpenTv(ChannelItem c)
    {
        InitTv();
        if (_server == null || _server.Id != c.ServerId) return;
        if (!_tvPanels.TryGetValue(c.Id, out var panel) || panel.IsDisposed)
        {
            panel = new TvPanel(_api, _server, c) { Visible = false, ShareHandler = ShareTvWindow, StopShareHandler = StopTvShare };
            panel.ChatRequested += () => ShowTextSurface();
            _tvPanels[c.Id] = panel;
            _contentHost.Controls.Add(panel);
        }
        _tvShown = panel;
        CloseResults();
        ShowSurface(Surface.Tv);
        _header.SetMode(dm: false, showMembersToggle: true);
        _header.SetTools(false, false);
        _header.SetChannel(c.Name, false, "TV — clique para assistir em tela cheia", "tv");
        _header.SetTvToggle(true, showingTv: true);
    }

    /// <summary>
    /// Transmite a janela do player na sala de voz em que você está, com a qualidade e o som escolhidos no próprio player
    /// (v6.33: a escolha aparece por cima da TV). Message null = começou; Picker = a pessoa escolhe a janela no VYRON.
    /// </summary>
    TvShareResult ShareTvWindow(IntPtr hwnd, string quality, bool audio)
    {
        if (hwnd == IntPtr.Zero) return new("O player ainda está abrindo. Tente de novo em instantes.");
        if (_voice == null) return new("Entre numa sala de voz do servidor para transmitir o que você está assistindo.");
        if (_voice is MainForm mf)
        {
            var msg = mf.ShareWindow(hwnd, audio, quality);
            if (msg != null) return new(msg);
            var used = mf.LastShareQuality;
            return new(null, Quality: used, Note: used != null && used != quality ? "Transmitindo em " + ScreenQuality.Get(used).Label + " (o máximo do seu plano)." : null);
        }
        if (_voice is LiveRoomForm lr)
        {
            // servidor próprio: o navegador da sala pede para escolher a janela "VYRON TV"; a TV sai da frente e volta depois
            ShowVoiceSurface();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            void Done(bool ok)
            {
                lr.ScreenPickDone -= Done;
                BeginInvoke(new Action(() => TvPanel.Active?.PickerDone(ok)));
            }
            lr.ScreenPickDone += Done;
            Activate();
            lr.StartScreenShare(quality, audio);
            _sidebar.Voice.Note("Escolha a janela \"VYRON TV\" para transmitir", 12000);
            return new(null, Picker: true);
        }
        return new("Esta sala não permite transmitir a tela.");
    }

    /// <summary>v6.33: o player de TV pediu para parar a transmissão.</summary>
    void StopTvShare()
    {
        if (_voice is MainForm mf) mf.StopScreenShare();
        else if (_voice is LiveRoomForm lr) lr.StopScreenShare();
    }

    /// <summary>v6.26: Estúdio (gravar a tela com a câmera e transmitir na sala).</summary>
    void OpenStudio()
    {
        StudioForm.ShareHandler = ShareStudioWindow;
        StudioForm.Open(this);
    }

    /// <summary>v6.34: "Tela + câmera" da sala de voz — abre o Estúdio no cartão rápido (tela, câmera do PC ou do celular, canto, transmitir).</summary>
    void OpenStudioQuick()
    {
        if (_voice == null) { ModernDialog.ShowInfo(this, "Tela + câmera", "Entre numa sala de voz primeiro."); return; }
        StudioForm.ShareHandler = ShareStudioWindow;
        StudioForm.Open(this, quick: true);
    }

    /// <summary>Transmite a janela do Estúdio na sala (só a imagem: o Estúdio é o próprio VYRON, o som da sala voltaria).</summary>
    string? ShareStudioWindow(IntPtr hwnd, bool videoOnly)
    {
        if (_voice == null) return "Entre numa sala de voz do servidor para transmitir.";
        if (_voice is MainForm mf) return mf.ShareWindow(hwnd, audio: false);
        if (_voice is LiveRoomForm lr)
        {
            ShowVoiceSurface();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            lr.StartScreenShare();
            return videoOnly
                ? "Na janela do VYRON, escolha a janela \"VYRON Estúdio — Saída\" e desmarque o som do PC (a sua voz já vai pelo microfone da sala)."
                : "Na janela do VYRON, escolha a janela \"Estúdio — VYRON\" e desmarque o som do PC (a sua voz já vai pelo microfone da sala).";
        }
        return "Esta sala não permite transmitir a tela.";
    }

    /// <summary>v6.31: celular como câmera na sala de voz ou chamada em que você está.</summary>
    void OpenPhoneCam()
    {
        if (_voice is IPhoneCamTarget t && !_voice.IsDisposed) PhoneCamDialog.Open(t, this);
        else ModernDialog.ShowInfo(this, "Câmera do celular", "Entre numa sala de voz ou numa chamada primeiro. Para gravar com a câmera do celular, use o Estúdio (Câmera → Câmera do celular).");
    }

    void RegisterTvHandlers(HubConnection hub)
    {
        // um admin mudou as listas do canal ou o "esconder +18"
        hub.On<int>("TvChanged", channelId => BeginInvoke(new Action(async () =>
        {
            if (_tvPanels.TryGetValue(channelId, out var p) && !p.IsDisposed) await p.ReloadConfig();
        })));
    }
}
