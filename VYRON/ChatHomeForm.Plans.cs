using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>v6.0 — Planos: avisos do servidor (Premium ligou, planos mudaram, câmera/tela fora do plano, sala trocou de app Tencent).</summary>
public sealed partial class ChatHomeForm
{
    void RegisterPlanHandlers(HubConnection hub)
    {
        hub.On<PlanInfo>("PremiumChanged", p => BeginInvoke(new Action(async () =>
        {
            PlanState.Apply(p);
            await ServerLimits.RefreshAsync(_api);
            await RefreshTrtcPermissions();   // v6.1
            await ThemeSync.RefreshAsync(_api, this);   // v6.1: visual Premium liga/desliga com o plano
            await PrivacyState.RefreshAsync(_api);      // v6.3: ocultar IP é do plano
            if (p.Premium && p.PlansOn) ModernDialog.ShowInfo(this, "💎 Premium", "Seu Premium está ativo" + (p.PremiumUntil is DateTime u ? $" até {u.ToLocalTime():dd/MM/yyyy}" : "") + ". Obrigado!");
        })));
        hub.On("PlansChanged", () => BeginInvoke(new Action(async () => { await PlanState.RefreshAsync(_api); await ServerLimits.RefreshAsync(_api); await RefreshTrtcPermissions(); await ThemeSync.RefreshAsync(_api, this); await PrivacyState.RefreshAsync(_api); })));
        // v6.1: o visual foi trocado em outro lugar (outro PC ou a web)
        hub.On("ThemeChanged", () => BeginInvoke(new Action(async () => await ThemeSync.RefreshAsync(_api, this))));
        hub.On<int, string, bool>("VoiceMediaDenied", (channelId, why, plansOn) => BeginInvoke(() =>
        {
            if (_voiceChannel?.Id != channelId) return;
            if (_voice is MainForm m) m.StopMediaDenied();
            else if (_voice is LiveRoomForm lr) lr.StopMedia();
            if (plansOn && ModernDialog.Confirm(this, "Câmera e tela", why + "\n\nVer os planos?", "Ver planos"))
            { using var d = new PremiumDialog(_api); d.ShowModal(this); }
            else if (!plansOn) ModernDialog.ShowInfo(this, "Câmera e tela", why);
        }));
        // o dono ligou/desligou o Tencent próprio: a sala troca de app TRTC → entra de novo
        hub.On<int>("VoiceRefresh", channelId => BeginInvoke(new Action(async () =>
        {
            if (_voice == null || _voiceChannel == null || _voiceChannel.Id != channelId || _switchingMode) return;
            _switchingMode = true;
            try { await ConnectVoice(_voiceChannel, _voiceServer, _voiceServerName, switching: true, quiet: true, force: true); }
            finally { _switchingMode = false; }
        })));
    }

    void OpenPremium() { using var d = new PremiumDialog(_api); d.ShowModal(this); }

    /// <summary>
    /// v6.1: sala do Tencent com permissões protegidas — o plano mudou, então o passe (PrivateMapKey) também:
    /// pega um novo no servidor e entrega ao TRTC sem sair da sala. O que o plano libera também vai para a sala.
    /// </summary>
    async Task RefreshTrtcPermissions()
    {
        if (_voice is not MainForm m || !m.ProtectedRoom || _voiceChannel == null) return;
        try
        {
            var (key, plan) = await _api.VoiceTrtcKey(_voiceChannel.Id);
            if (key != null) m.UpdatePrivateMapKey(key);
            if (plan != null) m.Plan = plan;
        }
        catch { /* sem rede: vale o passe atual até entrar de novo */ }
    }
}
