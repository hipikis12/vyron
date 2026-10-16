namespace Vyron;

/// <summary>
/// v6.6 — Miniatura da tela que você assiste nas salas do SERVIDOR PRÓPRIO (LiveKit), igual à das salas do Tencent (v5.8.1):
/// foi para um canal de texto, DM ou amigos assistindo uma transmissão → a sala vira uma janelinha no canto do VYRON
/// (só a tela, com uma barrinha). Arrasta pela barrinha; duplo clique ou ⤢ volta para a sala; ✕ fecha a miniatura
/// (você continua assistindo — ela volta na próxima vez que sair da sala). Se a tela estiver na janela flutuante do
/// navegador (⧉, por cima de tudo), a miniatura não aparece junto.
/// A sala não é recriada: é a mesma janela, só muda de tamanho e lugar — o som e a conexão continuam.
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _livePip;              // a sala do servidor próprio está em miniatura agora
    bool _livePipClosed;        // fechou a miniatura (até voltar para a sala)
    static Point? _livePipOffset;   // distância do canto inferior direito, lembrada enquanto o app está aberto

    void InitLivePip()
    {
        _contentHost.Resize += (_, _) => { if (_livePip && _voice is LiveRoomForm lr) PlaceLivePip(lr, keep: true); };
    }

    /// <summary>Prepara a sala nova do servidor próprio para a miniatura.</summary>
    void WireLivePip(LiveRoomForm v)
    {
        _livePip = false; _livePipClosed = false;
        v.PipReturnRequested += () => BeginInvoke(new Action(() => { if (ReferenceEquals(_voice, v)) ShowVoiceSurface(); }));
        v.PipCloseRequested += () => BeginInvoke(new Action(() => { if (!ReferenceEquals(_voice, v)) return; _livePipClosed = true; UpdateLivePip(); }));
        v.PipChanged += () => BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_voice, v)) return;
            if (_livePip) _livePipOffset = new Point(_contentHost.ClientSize.Width - v.Right, _contentHost.ClientSize.Height - v.Bottom);
            UpdateLivePip();
        }));
        v.WatchingChanged += (_, _) => BeginInvoke(new Action(() => { if (ReferenceEquals(_voice, v)) UpdateLivePip(); }));
    }

    /// <summary>Mostra ou esconde a miniatura conforme a tela atual (chamado pelo ShowSurface e pelos avisos da sala).</summary>
    void UpdateLivePip()
    {
        if (_voice is not LiveRoomForm lr || lr.IsDisposed) { _livePip = false; return; }
        if (_surface == Surface.Voice) _livePipClosed = false;
        bool want = _surface != Surface.Voice && lr.IsWatchingScreen && !_livePipClosed && !lr.NativePipActive;
        if (want == _livePip) { if (want) { PlaceLivePip(lr, keep: true); lr.Visible = true; lr.BringToFront(); } return; }
        _livePip = want;
        SuspendLayout();
        try
        {
            if (want)
            {
                lr.Dock = DockStyle.None;
                PlaceLivePip(lr, keep: false);
                lr.Visible = true;
                lr.BringToFront();
                lr.SetPip(true);
            }
            else
            {
                lr.SetPip(false);
                lr.Dock = DockStyle.Fill;
                lr.Visible = _surface == Surface.Voice;
                if (lr.Visible) lr.BringToFront();
            }
        }
        finally { ResumeLayout(true); }
    }

    /// <summary>Tamanho 16:9 + barrinha (menor em janelas pequenas), no canto inferior direito ou onde você arrastou.</summary>
    void PlaceLivePip(LiveRoomForm lr, bool keep)
    {
        var host = _contentHost.ClientSize;
        int w = Math.Clamp(Math.Min(384, host.Width / 2), 220, 384);
        int h = w * 9 / 16 + 30;
        var off = _livePipOffset ?? new Point(16, 16);
        int x = Math.Clamp(host.Width - w - off.X, 0, Math.Max(0, host.Width - w));
        int y = Math.Clamp(host.Height - h - off.Y, 0, Math.Max(0, host.Height - h));
        if (keep && lr.Width == w && lr.Height == h && lr.Left == x && lr.Top == y) return;
        lr.Bounds = new Rectangle(x, y, w, h);
    }
}
