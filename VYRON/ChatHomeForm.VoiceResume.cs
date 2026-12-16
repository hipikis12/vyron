using System.IO;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v6.14 — Voltar para a sala de voz depois de uma queda ou de uma atualização:
/// • enquanto você está numa sala de um servidor, o app guarda qual é (num arquivo, atualizado a cada minuto);
/// • o app reiniciou (atualização, troca de visual, travou/fechou sozinho) ou a internet caiu e a sala fechou →
///   ao voltar, ele entra sozinho na mesma sala, com o microfone/fone como estavam (até 15 minutos depois);
/// • saiu de propósito (botão desconectar, "Sair do VYRON", sair da conta, foi desconectado por um moderador, saiu do
///   servidor ou entrou numa chamada de DM) → não volta.
/// </summary>
public sealed partial class ChatHomeForm
{
    sealed record VoiceResumeInfo(int UserId, int ServerId, int ChannelId, string ChannelName, string ServerName, DateTime SavedAt, bool Muted, bool Deafened);

    static string VoiceResumePath => Path.Combine(AppPaths.LocalAppData, "VYRON", "voice-resume.json");
    static readonly TimeSpan VoiceResumeWindow = TimeSpan.FromMinutes(15);
    System.Windows.Forms.Timer? _resumeTouch;
    bool _resuming, _keepVoiceOnRestart;

    /// <summary>Guarda a sala atual (só salas de servidor; chamadas de DM não voltam sozinhas).</summary>
    void SaveVoiceResume()
    {
        if (_voiceChannel == null || _voiceChannel.Id <= 0 || _voiceServer == null || ClientSession.UserId <= 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(VoiceResumePath)!);
            var info = new VoiceResumeInfo(ClientSession.UserId, _voiceServer.Id, _voiceChannel.Id, _voiceChannel.Name, _voiceServerName, DateTime.UtcNow, _micMuted, _deafened);
            File.WriteAllText(VoiceResumePath, JsonSerializer.Serialize(info));
        }
        catch { }
        if (_resumeTouch == null)
        {
            _resumeTouch = new System.Windows.Forms.Timer { Interval = 60_000 };
            _resumeTouch.Tick += (_, _) => { if (_voice != null && _voiceChannel?.Id > 0) SaveVoiceResume(); else _resumeTouch?.Stop(); };   // v7.89: para ao sair da sala
            FormClosed += (_, _) => _resumeTouch?.Dispose();
        }
        if (!_resumeTouch.Enabled) _resumeTouch.Start();
    }

    static void ClearVoiceResume() { try { File.Delete(VoiceResumePath); } catch { } }

    static VoiceResumeInfo? LoadVoiceResume()
    {
        try { return File.Exists(VoiceResumePath) ? JsonSerializer.Deserialize<VoiceResumeInfo>(File.ReadAllText(VoiceResumePath)) : null; }
        catch { return null; }
    }

    /// <summary>Saiu da sala de propósito: não volta sozinho depois.</summary>
    void LeaveVoice()
    {
        StopVoiceRetry();   // v7.37: saiu de propósito
        ClearVoiceResume();
        CloseVoice();
    }

    /// <summary>Ao abrir o app e quando o tempo real volta: estava numa sala há pouco e não está mais → entra de novo.</summary>
    async Task TryResumeVoice(string why)
    {
        if (_resuming || _voice != null || _signingOut || _appClosing) return;
        var r = LoadVoiceResume();
        if (r == null) return;
        if (r.UserId != ClientSession.UserId || DateTime.UtcNow - r.SavedAt > VoiceResumeWindow) { ClearVoiceResume(); return; }
        var server = _serverList?.FirstOrDefault(s => s.Id == r.ServerId);
        if (server == null) { ClearVoiceResume(); return; }   // não está mais no servidor
        if (_hub == null || _hub.State != HubConnectionState.Connected) return;   // tenta de novo quando o tempo real voltar
        _resuming = true;
        try
        {
            var channel = (_server?.Id == server.Id ? _sidebar.Channels.Items.FirstOrDefault(x => x.Id == r.ChannelId) : null)
                          ?? new ChannelItem(r.ChannelId, server.Id, r.ChannelName, "Voice");
            _micMuted = r.Muted || r.Deafened; _deafened = r.Deafened; SyncAudioUi();
            ErrorReporter.Crumb("voz", $"voltando para a sala {channel.Id} ({why})");
            await ConnectVoice(channel, server, server.Name, switching: false, quiet: true);
            if (_voice != null && _voiceChannel?.Id == channel.Id) Toast($"Você voltou para {channel.Name}");
        }
        catch (Exception ex) { ErrorReporter.Crumb("voz", "voltar para a sala falhou: " + ex.Message); }
        finally { _resuming = false; }
    }
}
