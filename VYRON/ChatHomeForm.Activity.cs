using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v5.1 — "Jogando agora": o seu jogo é detectado neste computador e enviado ao servidor; o dos outros chega pelo
/// tempo real. Aparece com o ícone do jogo nas salas de voz, na lista de membros e na página de amigos.
/// Status "Invisível" ou a opção desligada nas Configurações = ninguém vê.
/// </summary>
public sealed partial class ChatHomeForm
{
    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    sealed record ActivityDto(int UserId, string Name, string Icon);

    void InitActivity()
    {
        GameDetector.Changed += OnMyGameChanged;
        AppSettings.Changed += OnActivitySettingsChanged;
        GameDetector.Start();
        var retry = new System.Windows.Forms.Timer { Interval = 15000 };   // se o servidor recusou (troca rápida demais), tenta de novo
        retry.Tick += async (_, _) => await PushMyActivity();
        retry.Start();
        FormClosed += (_, _) =>
        {
            retry.Dispose();
            GameDetector.Changed -= OnMyGameChanged;
            AppSettings.Changed -= OnActivitySettingsChanged;
            GameDetector.Stop();
        };
    }

    void RegisterActivityHandlers(HubConnection hub)
    {
        hub.On<int, string?, string?>("ActivityChanged", (uid, name, icon) => BeginInvoke(() =>
        {
            if (uid != ClientSession.UserId) Activities.Set(uid, name, icon);
        }));
    }

    /// <summary>Depois de conectar (ou reconectar) o tempo real: quem está jogando agora + o seu jogo.</summary>
    async Task SyncActivities()
    {
        if (_hub == null || _hub.State != HubConnectionState.Connected) return;
        try
        {
            var list = await _hub.InvokeAsync<List<ActivityDto>>("GetActivities");
            Activities.Clear();
            foreach (var a in list) if (a.UserId != ClientSession.UserId) Activities.Set(a.UserId, a.Name, a.Icon);
        }
        catch { /* servidor antigo: sem jogos */ }
        _sentGame = "";   // conexão nova: o servidor não sabe de nada ainda
        await PushMyActivity();
    }

    void OnMyGameChanged(GameInfo? game) => _ = PushMyActivity();

    void OnActivitySettingsChanged()
    {
        GameDetector.Rescan();
        if (InvokeRequired) BeginInvoke(new Action(async () => await PushMyActivity())); else _ = PushMyActivity();
    }

    string? _sentGame = "";   // o que o servidor já sabe ("" = nada enviado ainda)
    bool _profileReady;       // status carregado (antes disso não envia: pode estar "Invisível")

    async Task PushMyActivity()
    {
        if (!_profileReady) return;
        var game = GameDetector.Current;
        bool hidden = !AppSettings.Current.ShowGameActivity || _myStatus.Equals("Offline", StringComparison.OrdinalIgnoreCase);
        var show = hidden ? null : game;
        Activities.Set(ClientSession.UserId, show?.Name, show?.IconPng);   // você também vê o seu
        var key = show == null ? null : show.Name + "|" + show.Path;
        if (key == _sentGame || _hub == null || _hub.State != HubConnectionState.Connected) return;
        try { if (await _hub.InvokeAsync<bool>("SetActivity", show?.Name, show?.IconPng)) _sentGame = key; }
        catch { }
    }
}
