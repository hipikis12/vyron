using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v7.81 — "Estou numa chamada" visível na barra de tarefas do Windows:
///  • selo no ícone (fone verde = conectado; microfone cortado/fone vermelho = mutado/ensurdecido; tela roxa = transmitindo);
///  • título e texto da miniatura com a sala ("Em chamada: geral — Servidor X");
///  • botões na miniatura (passar o mouse): silenciar, ensurdecer e sair da chamada — sem abrir o app.
/// </summary>
public sealed partial class ChatHomeForm
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")] static extern int RegisterWindowMessage(string msg);
    static readonly int WM_TaskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");
    const int WM_COMMAND = 0x0111;

    sealed record CallTaskbar(string Short, string Long, CallBadgeKind Kind);

    CallTaskbar? CallTaskbarInfo()
    {
        if (_voice == null || _voiceChannel == null) return null;
        bool dm = _voiceChannel.Id < 0;
        var name = _voiceChannel.Name;
        var where = dm ? $"Em chamada com {name}" : $"Em chamada: {name}" + (_voiceServerName.Length > 0 ? $" — {_voiceServerName}" : "");
        var kind = _deafened || _serverDeafened ? CallBadgeKind.Deafened
                 : MicOff || _serverMuted ? CallBadgeKind.Muted
                 : _streaming ? CallBadgeKind.Live : CallBadgeKind.Connected;
        var state = kind switch
        {
            CallBadgeKind.Deafened => " • ensurdecido",
            CallBadgeKind.Muted => " • microfone desligado",
            CallBadgeKind.Live => " • transmitindo a tela",
            _ => _video ? " • câmera ligada" : "",
        };
        return new CallTaskbar(name, where + state, kind);
    }

    /// <summary>Mensagens do Windows para a barra de tarefas (chamado pelo WndProc da janela).</summary>
    bool HandleTaskbarMessage(ref Message m)
    {
        if (WM_TaskbarButtonCreated != 0 && m.Msg == WM_TaskbarButtonCreated)
        {
            TaskbarAttention.OnTaskbarButtonCreated(this);
            try { BeginInvoke(new Action(UpdateAttention)); } catch { }
            return false;   // segue para o tratamento normal
        }
        if (m.Msg == WM_COMMAND && (((long)m.WParam >> 16) & 0xFFFF) == TaskbarAttention.THBN_CLICKED)
        {
            var id = (uint)((long)m.WParam & 0xFFFF);
            BeginInvoke(() =>
            {
                if (_voice == null) return;
                if (id == TaskbarAttention.ThumbMic) ToggleMic();
                else if (id == TaskbarAttention.ThumbDeafen) ToggleDeafen();
                else if (id == TaskbarAttention.ThumbLeave) LeaveVoice();
            });
            m.Result = IntPtr.Zero;
            return true;
        }
        return false;
    }
}
