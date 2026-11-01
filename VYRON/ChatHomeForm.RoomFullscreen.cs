namespace Vyron;

/// <summary>
/// v7.03 — Tela cheia para quem assiste uma transmissão (sala do servidor próprio): a sala sai do meio do app e cobre a
/// JANELA inteira do VYRON (por cima da lista de servidores, canais e membros), só com a tela assistida e o botão "Voltar"
/// (ou Esc). v7.05: não toma mais o monitor — a janela continua do tamanho que estava, com a barra do Windows e as outras
/// janelas acessíveis (quem quiser o monitor todo maximiza a janela). A sala não é recriada — é a mesma que só muda de
/// lugar — então o som, a conexão e a imagem continuam sem piscar.
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _roomFull;

    void WireRoomFullscreen(LiveRoomForm v)
    {
        v.FullscreenRequested += on => BeginInvoke(new Action(() => { if (ReferenceEquals(_voice, v)) SetRoomFullscreen(v, on); }));
    }

    void SetRoomFullscreen(LiveRoomForm lr, bool on)
    {
        if (on == _roomFull || lr.IsDisposed) return;
        SuspendLayout();
        try
        {
            if (on)
            {
                if (_surface != Surface.Voice) ShowVoiceSurface();   // estava na miniatura: volta para a sala antes
                _roomFull = true;
                lr.Parent = this;
                lr.Dock = DockStyle.Fill;
                lr.Visible = true;
                lr.BringToFront();
            }
            else
            {
                _roomFull = false;
                lr.Parent = _contentHost;
                lr.Dock = DockStyle.Fill;
                lr.Visible = _surface == Surface.Voice;
                if (lr.Visible) lr.BringToFront();
            }
        }
        finally { ResumeLayout(true); }
    }

    /// <summary>Saindo da sala (ou trocando de sala) em tela cheia: o app volta ao normal antes.</summary>
    void ExitRoomFullscreen()
    {
        if (!_roomFull) return;
        if (_voice is LiveRoomForm lr && !lr.IsDisposed) { SetRoomFullscreen(lr, false); lr.ExitFullscreen(); return; }
        _roomFull = false;
    }
}
