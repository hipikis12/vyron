using System.IO;
using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v6.21 — Mensagem de áudio no canal e na DM. O 🎙 do campo de mensagem abre a barra de gravação na própria conversa
/// (o mesmo código da versão web): lá a pessoa escolhe "⏱ Temporário" antes de enviar. Temporário = cada pessoa ouve uma
/// vez e some (quem enviou não ouve de novo; na DM, o arquivo é apagado no servidor assim que a outra pessoa ouve).
/// </summary>
public sealed partial class ChatHomeForm
{
    (bool Dm, long DmId, int ChannelId)? _voiceTarget;

    void InitVoiceMessages()
    {
        _composer.VoiceButton = true;
        _composer.VoiceRequested += StartVoiceMessage;
        _view.VoiceRecorded += (bytes, mime, ext, ms, wave, once) => BeginInvoke(new Action(async () => await SendVoiceMessage(bytes, mime, ext, ms, wave, once)));
        _view.VoiceCancelled += () => _voiceTarget = null;
        _view.NoticeRequested += t => BeginInvoke(() => { if (!string.IsNullOrWhiteSpace(t)) ModernDialog.ShowInfo(this, "Mensagem de áudio", t); });
    }

    void RegisterVoiceMessageHandlers(HubConnection hub)
    {
        hub.On<VoiceHeardEvent>("VoiceHeard", e => BeginInvoke(() =>
        {
            bool here = e.Scope == "d" ? InDm && e.RoomId == _dmId : !_homeMode && e.RoomId == _channelId;
            if (here) _view.VoiceHeard(e.AttachmentId, e.UserId, e.Gone);
        }));
    }

    void StartVoiceMessage()
    {
        if (!CanUploadHere) { ModernDialog.ShowInfo(this, "Mensagem de áudio", "Abra um canal de texto ou uma conversa primeiro."); return; }
        if (_voiceTarget != null) return;   // já gravando
        _voiceTarget = (InDm, _dmId, _channelId);   // destino fixado agora (a gravação é cancelada se trocar de conversa)
        _view.StartVoiceRecording();
    }

    async Task SendVoiceMessage(byte[] bytes, string mime, string ext, int ms, string wave, bool once)
    {
        var t = _voiceTarget; _voiceTarget = null;
        if (t == null || bytes.Length == 0) return;
        var safeExt = new string((ext ?? "webm").Where(char.IsAsciiLetterOrDigit).Take(5).ToArray());
        var dir = Path.Combine(Path.GetTempPath(), "VYRON"); Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"audio-{DateTime.Now:yyyyMMdd-HHmmss}.{(safeExt.Length > 0 ? safeExt : "webm")}");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            var label = once ? "Enviando áudio temporário" : "Enviando áudio";
            _transfer.SetProgress(label, 0);
            var p = new Progress<int>(v => _transfer.SetProgress(label, v));
            var route = t.Value.Dm ? $"/api/social/dms/{t.Value.DmId}/files" : $"/api/channels/{t.Value.ChannelId}/files";
            var exp = t.Value.Dm ? AppSettings.Current.ExpireDmMinutes : AppSettings.Current.ExpireChannelMinutes;
            await _api.UploadVoice(route, path, mime, ms, wave, once, exp, p);
            _transfer.SetProgress(once ? "Áudio temporário enviado" : "Áudio enviado", 100);
            await Task.Delay(500);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Áudio não enviado", ex.Message); }
        finally
        {
            _transfer.Visible = false;
            try { File.Delete(path); } catch { }
        }
    }
}
