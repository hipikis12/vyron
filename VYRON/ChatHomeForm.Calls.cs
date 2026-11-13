using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v7.39 — central de chamadas do servidor no app para Windows:
///  • toca em todos os seus aparelhos e para em todos quando você atende em um (aqui aparece "Atendida no celular");
///  • recusar aqui vale para todos; sem resposta → "📞 Chamada perdida" na conversa (o servidor grava);
///  • ➕ na barra de voz chama mais pessoas: a chamada vira em grupo numa sala da VPS de voz (mesma tela das salas).
/// Servidor antigo (sem a central) → o jeito de antes (RingDirect/DirectRing).
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _callsV2;                 // o servidor tem a central de chamadas
    string _callId = "";           // chamada em que você está (a dois ou em grupo)
    bool _groupCall, _upgrading;
    string _incomingCallId = "";
    readonly Dictionary<string, JsonElement> _pendingCalls = new();
    static readonly JsonSerializerOptions CallJson = new(JsonSerializerDefaults.Web);

    static string JS(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static long JL(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    static bool JB(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
    static string Where(string device) => device switch { "android" => "no celular", "pc" => "no PC", "web" => "na web", _ => "em outro aparelho" };
    bool HubOn => _hub != null && _hub.State == HubConnectionState.Connected;

    void RegisterCallHandlers(HubConnection hub)
    {
        hub.On<JsonElement>("CallRing", d => { var c = d.Clone(); BeginInvoke(new Action(async () => await OnCallRing(c))); });
        hub.On<JsonElement>("CallEnded", e => { var c = e.Clone(); BeginInvoke(new Action(async () => await OnCallEnded(c))); });
        hub.On<JsonElement>("CallUpdate", d => { var c = d.Clone(); BeginInvoke(new Action(async () => await OnCallUpdate(c))); });
    }

    /// <summary>Conectou/reconectou: avisa que entende a chamada nova e pega o que está tocando agora.</summary>
    async Task CallsHello()
    {
        if (!HubOn) return;
        JsonElement h;
        try { h = await _hub!.InvokeAsync<JsonElement>("CallsHello", "pc"); _callsV2 = true; }
        catch { _callsV2 = false; return; }   // servidor antigo: o jeito de antes
        if (h.TryGetProperty("active", out var a) && a.ValueKind == JsonValueKind.Object && JS(a, "callId") is { Length: > 0 } aid && aid == _callId)
            try { await _hub!.InvokeAsync("CallResume", aid); } catch { }
        JsonElement? first = null;
        if (h.TryGetProperty("ringing", out var r) && r.ValueKind == JsonValueKind.Array)
            foreach (var d in r.EnumerateArray()) { var c = d.Clone(); _pendingCalls[JS(c, "callId")] = c; first ??= c; }
        if (first is JsonElement f && _incoming == null && _voice == null) BeginInvoke(new Action(async () => await OnCallRing(f)));
    }

    async Task OnCallRing(JsonElement d)
    {
        var id = JS(d, "callId"); if (id.Length == 0) return;
        _pendingCalls[id] = d;
        if (id == _callId || _incoming != null) return;
        var name = JS(d, "fromName"); bool group = JB(d, "group");
        if (_voice != null && (_callId.Length > 0 || _voice is P2PCallForm)) { Toast($"📞 {name} está te ligando (você já está numa chamada)."); return; }
        if (!Visible || WindowState == FormWindowState.Minimized) RestoreFromTray();
        if (!SoundBank.Play("ringIn", loop: true)) { try { System.Media.SystemSounds.Asterisk.Play(); } catch { } }
        if (HubOn) try { await _hub!.InvokeAsync("CallRinging", id); } catch { }
        using var dlg = new IncomingCallDialog(JL(d, "conversationId"), (int)JL(d, "fromUserId"), name,
            group ? "te chamou para uma chamada em grupo" : JB(d, "video") ? "está te ligando com vídeo..." : null, (int)JL(d, "expiresIn"));
        _incoming = dlg; _incomingCallId = id;
        bool answer;
        try { answer = dlg.ShowModal(this) == DialogResult.OK; }
        finally { SoundBank.Stop("ringIn"); }
        _incoming = null; _incomingCallId = "";
        if (dlg.Silent) return;   // acabou o tempo ou o servidor fechou (atendida em outro aparelho, desistiram)
        if (!answer) { if (HubOn) try { await _hub!.InvokeAsync("CallDecline", id); } catch { } return; }
        await AcceptCall(id);
    }

    /// <summary>Atende aqui. O servidor escolhe UM aparelho: se outro já atendeu, avisa onde.</summary>
    async Task AcceptCall(string id)
    {
        if (!HubOn) { ModernDialog.ShowInfo(this, "Chamada", "Sem conexão com o servidor agora."); return; }
        JsonElement r;
        try { r = await _hub!.InvokeAsync<JsonElement>("CallAnswer", id, "pc"); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Chamada", Clean(ex.Message)); return; }
        if (!JB(r, "ok"))
        {
            var why = JS(r, "reason");
            Toast(why.StartsWith("elsewhere:") ? "📞 Essa chamada já foi atendida " + Where(why[10..]) + "." : "📞 Essa chamada já acabou.");
            return;
        }
        var call = r.TryGetProperty("call", out var c) && c.ValueKind == JsonValueKind.Object ? c.Clone() : _pendingCalls.GetValueOrDefault(id);
        _pendingCalls.Remove(id);
        if (call.ValueKind != JsonValueKind.Object) return;
        if (JS(call, "mode") == "room") { await JoinGroupCall(id, call); return; }
        long conv = JL(call, "conversationId");
        await LoadDms();
        var from = JS(call, "fromName");
        var d = _dms.FirstOrDefault(x => x.Id == conv) ?? new DmItem(conv, (int)JL(call, "fromUserId"), from, "", null, 0, from);
        await OpenDm(d);
        await StartDmCall(ring: false);
        _callId = id;
    }

    async Task OnCallEnded(JsonElement e)
    {
        var id = JS(e, "callId"); var reason = JS(e, "reason");
        _pendingCalls.Remove(id);
        if (_incoming != null && _incomingCallId == id)
        {
            _incoming.Silent = true; _incoming.Close();
            if (reason == "elsewhere") Toast("📞 Chamada atendida " + Where(JS(e, "device")) + ".");
            else if (reason == "missed") Toast("📞 Chamada perdida.");
        }
        if (id.Length == 0 || id != _callId || reason.EndsWith("-here")) return;
        _callId = ""; _groupCall = false;
        await StopRinging();
        var name = _dm?.Name ?? "A outra pessoa";
        Toast(reason switch
        {
            "declined" => $"{name} recusou a chamada.", "noanswer" => $"{name} não atendeu.", "offline" => "A chamada caiu: o outro lado ficou sem conexão.",
            "canceled" => "Chamada cancelada.", _ => "Chamada encerrada."
        });
        var v = _voice;
        if (v is P2PCallForm pc) pc.Receive("bye", "{\"sid\":\"\"}");
        await Task.Delay(reason == "hangup" ? 300 : 2500);
        if (v != null && ReferenceEquals(_voice, v) && _callId.Length == 0) LeaveVoice();
    }

    async Task OnCallUpdate(JsonElement d)
    {
        var id = JS(d, "callId");
        if (_pendingCalls.ContainsKey(id)) _pendingCalls[id] = d;
        if (id.Length == 0 || id != _callId) return;
        if (JS(d, "mode") == "room" && !_groupCall) { await JoinGroupCall(id, d); return; }   // alguém chamou mais gente
        if (JS(d, "state") == "ringing" && d.TryGetProperty("members", out var ms) && ms.ValueKind == JsonValueKind.Array)
            foreach (var m in ms.EnumerateArray())
            {
                if (JL(m, "userId") == ClientSession.UserId || !m.TryGetProperty("ringingOn", out var on) || on.ValueKind != JsonValueKind.Array || on.GetArrayLength() == 0) continue;
                Toast("📞 Tocando " + string.Join(" e ", on.EnumerateArray().Select(x => Where(x.GetString() ?? ""))) + "...");
            }
    }

    /// <summary>Entra na sala da chamada em grupo (mesma tela das salas de voz do servidor próprio).</summary>
    async Task JoinGroupCall(string id, JsonElement? about = null)
    {
        if (!HubOn) return;
        JsonElement p;
        try { p = await _hub!.InvokeAsync<JsonElement>("CallRoom", id); }
        catch (Exception ex) { Toast(Clean(ex.Message)); return; }
        _upgrading = true;
        try { CloseVoice(); } finally { _upgrading = false; }
        PlanInfo? ent = null;
        try { if (p.TryGetProperty("ent", out var en) && en.ValueKind == JsonValueKind.Object) ent = en.Deserialize<PlanInfo>(CallJson); } catch { }
        // v7.44: chamada a dois com o app Android (voz nativa) também vem pela sala — o título é o nome da pessoa
        var title = "Chamada em grupo";
        var src = about ?? _pendingCalls.GetValueOrDefault(id);
        if (src is { ValueKind: JsonValueKind.Object } pc && pc.TryGetProperty("members", out var ms) && ms.ValueKind == JsonValueKind.Array && ms.GetArrayLength() <= 2)
            title = "Chamada com " + string.Join("", ms.EnumerateArray().Where(m => JL(m, "userId") != ClientSession.UserId).Select(m => JS(m, "name")).Take(1));
        var info = new VoiceConnectInfo("livekit", -1, title, JS(p, "identity"), JS(p, "url"), JS(p, "token"), null, null, true, ent);
        var pseudo = new ChannelItem(-1, 0, title, "Voice");
        var v = new LiveRoomForm(info, _myName, _myAvatar)
        {
            TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill,
            InitialMicMuted = _micMuted || _deafened, InitialDeafened = _deafened, ResolveUser = ResolveTrtcUser
        };
        v.IceProvider = () => _api.IceServers();
        v.Dropped += _ => BeginInvoke(new Action(() => { if (ReferenceEquals(_voice, v)) { Toast("📞 A chamada em grupo caiu."); LeaveVoice(); } }));
        v.ConnectFailed += msg => BeginInvoke(new Action(() => { if (ReferenceEquals(_voice, v)) { Toast("📞 Não conectou na chamada em grupo: " + msg); LeaveVoice(); } }));
        AttachCall(v, pseudo, title, null, true);
        _callId = id; _groupCall = true;
        _sidebar.Voice.SetAddPerson(true);
    }

    /// <summary>Fechou a chamada aqui (botão, saiu, trocou de sala): avisa a central (o outro lado para na hora).</summary>
    void EndCallOnServer(string why)
    {
        if (_callId.Length == 0 || _upgrading) return;
        var id = _callId; _callId = ""; _groupCall = false;
        if (HubOn) _ = _hub!.InvokeAsync("CallHangup", id, why).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    /// <summary>➕ chamar mais pessoas (só amigos). Com 3 pessoas ou mais a chamada passa para a sala na VPS de voz.</summary>
    async Task AddPeopleToCall()
    {
        if (_callId.Length == 0 || !HubOn) { Toast("Espere a chamada conectar para adicionar mais pessoas."); return; }
        List<SocialUserItem> friends;
        try { friends = await _api.Friends(); } catch (Exception ex) { ModernDialog.ShowError(this, "Adicionar à chamada", ex.Message); return; }
        var skip = new HashSet<int> { ClientSession.UserId };
        if (_dm != null) skip.Add(_dm.OtherUserId);
        var list = friends.Where(f => !skip.Contains(f.Id)).ToList();
        if (list.Count == 0) { ModernDialog.ShowInfo(this, "Adicionar à chamada", "Todos os seus amigos já estão na chamada (ou você ainda não tem amigos no VYRON)."); return; }
        using var dlg = new PickPeopleDialog(list);
        if (dlg.ShowModal(this) != DialogResult.OK || dlg.Picked.Count == 0) return;
        try
        {
            var r = await _hub!.InvokeAsync<JsonElement>("CallInvite", _callId, dlg.Picked.ToArray());
            var added = r.TryGetProperty("added", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.GetString()).ToList() : new();
            var skipped = r.TryGetProperty("skipped", out var s) && s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Select(x => x.GetString()).ToList() : new();
            if (added.Count > 0) Toast("📞 Chamando " + string.Join(", ", added) + "...");
            if (skipped.Count > 0) ModernDialog.ShowInfo(this, "Adicionar à chamada", "Não chamados: " + string.Join(", ", skipped));
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Adicionar à chamada", Clean(ex.Message)); }
    }
}

/// <summary>v7.39: escolher amigos para chamar.</summary>
internal sealed class PickPeopleDialog : ModernModal
{
    readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly List<SocialUserItem> _people;
    public List<int> Picked { get; } = new();

    public PickPeopleDialog(List<SocialUserItem> people) : base("Adicionar à chamada", "Só amigos podem ser chamados.", 380)
    {
        _people = people;
        _list.BackColor = ModernTheme.Bg; _list.ForeColor = ModernTheme.Text; _list.Font = ModernTheme.F(10.5f);
        foreach (var p in people) _list.Items.Add((string.IsNullOrWhiteSpace(p.DisplayName) ? p.Username : p.DisplayName) + (p.Status is "Online" or "Away" or "Busy" ? "  · online" : ""));
        Body.Controls.Add(_list);
        AddFooterButton("Chamar", ButtonKind.Primary, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Secondary, DialogResult.Cancel);
        SetBodyHeight(Math.Min(320, 30 + people.Count * 24));
        FormClosing += (_, _) => { if (DialogResult == DialogResult.OK) foreach (int i in _list.CheckedIndices) Picked.Add(_people[i].Id); };
    }
}
