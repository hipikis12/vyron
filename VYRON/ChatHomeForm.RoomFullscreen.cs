namespace Vyron;

/// <summary>
/// v7.03 — Tela cheia para quem assiste uma transmissão (sala do servidor próprio).
/// v7.07 — tela cheia DE VERDADE: a sala vai para uma janela sem borda, do tamanho do monitor inteiro e por cima de tudo
/// (inclusive da barra de tarefas do Windows e da barra de título do VYRON), só com a tela assistida e o "← Voltar" (ou Esc,
/// ou 2 cliques). A sala não é recriada — é a mesma que só muda de janela — então o som, a conexão e a imagem continuam
/// sem piscar. Saindo, ela volta para o lugar dela no app.
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _roomFull;
    Form? _fullHost;

    void WireRoomFullscreen(LiveRoomForm v)
    {
        v.FullscreenRequested += on => BeginInvoke(new Action(() => { if (ReferenceEquals(_voice, v)) SetRoomFullscreen(v, on); }));
        if (GameSaver.Level > 0) v.SetSaver(GameSaver.Level);   // v7.17: entrou na sala com o VYRON em segundo plano
    }

    void SetRoomFullscreen(LiveRoomForm lr, bool on)
    {
        if (on == _roomFull || lr.IsDisposed) return;
        if (on)
        {
            if (_surface != Surface.Voice) ShowVoiceSurface();   // estava na miniatura: volta para a sala antes
            var screen = Screen.FromControl(this).Bounds;
            var host = new Form
            {
                Text = "VYRON — tela cheia", FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Bounds = screen, TopMost = true, ShowInTaskbar = false, BackColor = Color.Black, Icon = Icon
            };
            host.FormClosing += (_, e) =>
            {   // Alt+F4 na tela cheia: só sai da tela cheia (não fecha nada do app)
                if (!_roomFull) return;
                e.Cancel = true;
                if (!lr.IsDisposed) { SetRoomFullscreen(lr, false); lr.ExitFullscreen(); }
            };
            _roomFull = true;
            _fullHost = host;
            host.Show(this);
            host.Bounds = screen;   // depois de aparecer: o Windows não encolhe para a área de trabalho
            lr.Parent = host;
            lr.Dock = DockStyle.Fill;
            lr.Visible = true;
            lr.BringToFront();
            host.Activate();
            lr.Focus();
        }
        else
        {
            _roomFull = false;
            SuspendLayout();
            try
            {
                lr.Parent = _contentHost;
                lr.Dock = DockStyle.Fill;
                lr.Visible = _surface == Surface.Voice;
                if (lr.Visible) lr.BringToFront();
            }
            finally { ResumeLayout(true); }
            var host = _fullHost; _fullHost = null;
            if (host != null) { try { host.Hide(); host.Dispose(); } catch { } }
            Activate();
        }
    }

    // ── v7.17: economia com o VYRON atrás de um jogo ou minimizado ──
    void InitGameSaver()
    {
        GameSaver.Start(this, () => _roomFull);
        GameSaver.Changed += OnGameSaver;
        FormClosed += (_, _) => GameSaver.Changed -= OnGameSaver;
        // v7.17.1: voltou para o VYRON → acorda o chat e confere na hora (não espera a próxima medida de 2 s)
        Activated += (_, _) => { _view.Wake(); GameSaver.Poke(); };
        Resize += (_, _) =>
        {
            if (WindowState != FormWindowState.Minimized && Visible) { _view.Wake(); GameSaver.Poke(); }
            else if (GameSaver.Level >= 2) _view.SetSaver(2, true);   // já estava na profunda (jogo por cima) e agora minimizou
        };
        VisibleChanged += (_, _) => { if (Visible) { _view.Wake(); GameSaver.Poke(); } };
    }

    void OnGameSaver(int level)
    {
        if (IsDisposed) return;
        try { _view.SetSaver(level, !Visible || WindowState == FormWindowState.Minimized); } catch { }
        if (_voice is LiveRoomForm lr && !lr.IsDisposed) lr.SetSaver(level);
        AvatarCache.Paused = level >= 1;   // avatares animados param (voltam na hora)
        _ = GameSaver.ApplyChatPriority(level >= 1);
    }

    /// <summary>Saindo da sala (ou trocando de sala) em tela cheia: o app volta ao normal antes.</summary>
    void ExitRoomFullscreen()
    {
        if (!_roomFull) return;
        if (_voice is LiveRoomForm lr && !lr.IsDisposed) { SetRoomFullscreen(lr, false); lr.ExitFullscreen(); return; }
        _roomFull = false;
        var host = _fullHost; _fullHost = null;
        if (host != null) { try { host.Hide(); host.Dispose(); } catch { } }
    }
}
