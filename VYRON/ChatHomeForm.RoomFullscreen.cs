namespace Vyron;

/// <summary>
/// v7.03 — Tela cheia para quem assiste uma transmissão (sala do servidor próprio): a sala sai do meio do app e cobre o
/// monitor inteiro, por cima de tudo, só com a tela assistida e o botão "Voltar" (ou Esc). A sala não é recriada — é a
/// mesma janela que só muda de lugar — então o som, a conexão e a imagem continuam sem piscar.
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _roomFull;
    Rectangle _roomFullBounds;
    FormWindowState _roomFullState;
    FormBorderStyle _roomFullBorder;
    bool _roomFullTopMost;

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
                _roomFullState = WindowState; _roomFullBorder = FormBorderStyle; _roomFullTopMost = TopMost;
                _roomFullBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var screen = Screen.FromControl(this).Bounds;
                _roomFull = true;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = screen;
                TopMost = true;
                lr.Parent = this;
                lr.Dock = DockStyle.Fill;
                lr.Visible = true;
                lr.BringToFront();
                Activate();
            }
            else
            {
                _roomFull = false;
                lr.Parent = _contentHost;
                lr.Dock = DockStyle.Fill;
                lr.Visible = _surface == Surface.Voice;
                if (lr.Visible) lr.BringToFront();
                TopMost = _roomFullTopMost;
                FormBorderStyle = _roomFullBorder;
                if (_roomFullBounds.Width > 0) Bounds = _roomFullBounds;
                WindowState = _roomFullState == FormWindowState.Minimized ? FormWindowState.Normal : _roomFullState;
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
        TopMost = _roomFullTopMost;
        FormBorderStyle = _roomFullBorder;
        if (_roomFullBounds.Width > 0) Bounds = _roomFullBounds;
        WindowState = _roomFullState == FormWindowState.Minimized ? FormWindowState.Normal : _roomFullState;
    }
}
