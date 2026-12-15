using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Controllers;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.39: central de chamadas. A chamada passa a ter estado no servidor (antes cada aparelho cuidava sozinho):
///  • toca em TODOS os aparelhos da pessoa (PC, web, Android) e de novo em quem conectar/reconectar enquanto toca;
///  • cada aparelho confirma "estou tocando" → quem liga vê onde tocou;
///  • só UM aparelho atende (os outros param e mostram "Atendida no …") e os sinais vão só para ele;
///  • recusar em qualquer aparelho vale para todos; sem resposta em 40 s → "📞 Chamada perdida" gravada na conversa;
///  • quem ligou caiu (sem conexão por 10 s) → a chamada acaba e o outro lado para de tocar;
///  • chamada em grupo: "➕ Adicionar pessoa" passa a chamada para uma sala privada numa VPS de voz (LiveKit);
///  • motivo do fim de cada chamada guardado (painel /admin › Chamadas).
/// Compatível com o app para Windows antigo (RingDirect/DirectRing/CallSignal continuam funcionando).
/// </summary>
public sealed class CallCenter(IHubContext<ChatHub> hub, IServiceScopeFactory scopes, LiveKitService livekit, ILogger<CallCenter> log)
{
    public const int RingSeconds = 40;
    public const int FreeMax = 4, PremiumMax = 10;

    public sealed class Member
    {
        public int UserId; public string Name = ""; public string Avatar = "";
        /// <summary>ringing | joined | declined | missed | left</summary>
        public string State = "ringing";
        public string? Conn; public string Device = "";
        public long ConvId;   // conversa direta com quem chamou (onde fica a "chamada perdida")
        public int InvitedBy;
        public DateTime InvitedAt = DateTime.UtcNow; public DateTime? JoinedAt;
        public readonly HashSet<string> RingingOn = new();
        public DateTime? GoneSince;   // sem nenhuma conexão desde…
        public bool Repushed;          // v7.42: o aviso do celular já foi mandado de novo (ninguém confirmou que tocou)
    }

    public sealed class Call
    {
        public string Id = Guid.NewGuid().ToString("N")[..16];
        public long ConvId; public int CallerId; public bool Video; public bool Legacy;
        /// <summary>p2p (duas pessoas, direto) | room (grupo, VPS de voz)</summary>
        public string Mode = "p2p";
        /// <summary>ringing | active | ended</summary>
        public string State = "ringing";
        public DateTime CreatedAt = DateTime.UtcNow; public DateTime? AnsweredAt, EndedAt;
        public string EndReason = ""; public int MaxPeople = FreeMax;
        public readonly Dictionary<int, Member> Members = new();
        public readonly List<string> Log = new();
        public Member Caller => Members[CallerId];
        public void Note(string what) { lock (Log) { if (Log.Count < 80) Log.Add($"{(DateTime.UtcNow - CreatedAt).TotalSeconds,6:0.0}s {what}"); } }
    }

    readonly ConcurrentDictionary<string, Call> _calls = new();
    /// <summary>conexões que entendem a chamada nova (web/Android/Windows ≥ 7.39) → aparelho</summary>
    static readonly ConcurrentDictionary<string, string> V2 = new();
    readonly ConcurrentQueue<object> _history = new();

    public static void Forget(string conn) => V2.TryRemove(conn, out _);
    public static string DeviceOf(string conn) => V2.TryGetValue(conn, out var d) ? d : "pc";
    static string CleanDevice(string? d) { d = d?.Split('+')[0]; return d is "android" or "web" or "pc" ? d : "web"; }
    /// <summary>v7.44: "android+native" — o app Android fala pela voz nativa: a chamada vai para a sala na VPS de voz.</summary>
    static bool NativeOf(string? d) => d != null && d.EndsWith("+native", StringComparison.Ordinal);
    public static string DeviceLabel(string d) => d switch { "android" => "no celular", "pc" => "no PC", _ => "na web" };

    static bool IsLive(int uid, string? conn) => conn != null && ChatHub.ConnectionIds(uid).Contains(conn);
    static List<string> Legacy(int uid) => ChatHub.ConnectionIds(uid).Where(c => !V2.ContainsKey(c)).ToList();

    // ── consultas ──────────────────────────────────────────────
    public Call? Get(string? id) => id != null && _calls.TryGetValue(id, out var c) && c.State != "ended" ? c : null;
    /// <summary>Chamada a dois desta conversa (tocando ou em andamento).</summary>
    public Call? ByConv(long conv) => _calls.Values.FirstOrDefault(c => c.State != "ended" && c.ConvId == conv && c.Members.Count <= 2);   // v7.44: a dois (direta ou na sala)
    public IEnumerable<Call> Of(int uid) => _calls.Values.Where(c => c.State != "ended" && c.Members.ContainsKey(uid));

    public object Dto(Call c, int forUser)
    {
        lock (c)
        {
            var m = c.Members.GetValueOrDefault(forUser);
            int fromId = m != null && m.InvitedBy > 0 ? m.InvitedBy : c.CallerId;
            var f = c.Members.GetValueOrDefault(fromId);
            long convId = m != null && m.ConvId > 0 ? m.ConvId : c.ConvId;
            return new
            {
                callId = c.Id, conversationId = convId, state = c.State, mode = c.Mode, video = c.Video,
                fromUserId = fromId,
                fromName = f?.Name ?? "",
                fromAvatar = f?.Avatar ?? "",
                group = c.Members.Count > 2,   // v7.44: a dois na sala (voz nativa do Android) não é "grupo"
                maxPeople = c.MaxPeople,
                members = c.Members.Values.Select(x => new { userId = x.UserId, name = x.Name, avatar = x.Avatar, state = x.State, device = x.Device, ringingOn = x.RingingOn.ToList() }).ToList(),
                expiresIn = c.State == "ringing" || (m?.State == "ringing") ? Math.Max(1, RingSeconds - (int)(DateTime.UtcNow - (m?.InvitedAt ?? c.CreatedAt)).TotalSeconds) : 0
            };
        }
    }

    // ── aparelho conectou ──────────────────────────────────────
    /// <summary>O aparelho entende a chamada nova: devolve o que está tocando para a pessoa e a chamada em que ela está.</summary>
    public object Hello(int uid, string conn, string? device)
    {
        V2[conn] = CleanDevice(device);
        var ringing = new List<object>(); object? active = null;
        foreach (var c in Of(uid))
        {
            Member m; lock (c) { m = c.Members[uid]; m.GoneSince = null; }
            if (m.State == "ringing") ringing.Add(Dto(c, uid));
            else if (m.State == "joined") active = Dto(c, uid);
        }
        return new { ringing, active, ringSeconds = RingSeconds };
    }

    /// <summary>App antigo conectou enquanto toca: o toque de antes (DirectRing).</summary>
    public async Task LegacyConnected(int uid, string conn)
    {
        foreach (var c in Of(uid).ToList())
        {
            Member? m; lock (c) m = c.Members.GetValueOrDefault(uid);
            if (m is { State: "ringing" } && c.Mode == "p2p" && m.ConvId > 0)
                try { await hub.Clients.Client(conn).SendAsync("DirectRing", m.ConvId, c.CallerId, c.Caller.Name, true); } catch { }
        }
    }

    public void Disconnected(int uid, string conn)
    {
        Forget(conn);
        foreach (var c in Of(uid))
            lock (c)
                if (c.Members.TryGetValue(uid, out var m) && (m.Conn == conn || m.State == "ringing") && ChatHub.ConnectionIds(uid).Count == 0)
                    m.GoneSince ??= DateTime.UtcNow;
    }

    // ── ligar ──────────────────────────────────────────────────
    public sealed record StartResult(Call Call, int Devices, bool Push);

    /// <summary>Liga para a conversa direta. Se já tem chamada dessa conversa tocando, devolve a mesma.</summary>
    public async Task<StartResult> Start(int uid, string conn, long conv, bool video, bool legacy, string? device = null)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var dc = await db.DirectConversations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == conv && (x.User1Id == uid || x.User2Id == uid))
            ?? throw new HubException("Sem acesso à conversa.");
        int other = dc.User1Id == uid ? dc.User2Id : dc.User1Id;
        if (await db.UserBlocks.AnyAsync(x => (x.BlockerUserId == uid && x.BlockedUserId == other) || (x.BlockerUserId == other && x.BlockedUserId == uid)))
            throw new HubException("Não é possível ligar para esta pessoa.");
        // a outra pessoa já está te ligando nesta conversa: vira atender (os dois apertaram "ligar" juntos)
        if (ByConv(conv) is { } existing)
        {
            if (existing.CallerId == uid) { lock (existing) { existing.Caller.Conn = conn; existing.Caller.GoneSince = null; } return new(existing, ChatHub.ConnectionIds(other).Count, true); }
            throw new HubException("busy:" + existing.Id);
        }
        // a pessoa está em outra chamada (atendida): avisa "ocupado" em vez de tocar
        if (Of(other).Any(c => c.State == "active" && c.Members.TryGetValue(other, out var om) && om.State == "joined"))
        {
            var bc = NewCall(uid, conn, conv, video, legacy, device);
            await FillCaller(db, bc, uid);
            await AddMember(db, bc, other, uid, conv);
            bc.Note("ocupado em outra chamada");
            await End(bc, "busy", uid, notifyCaller: false);
            throw new HubException("Ocupado: a pessoa está em outra chamada agora.");
        }
        var call = NewCall(uid, conn, conv, video, legacy, device);
        await FillCaller(db, call, uid);
        var callee = await AddMember(db, call, other, uid, conv);
        if (!legacy && NativeOf(device) && Features.AndroidNativeVoiceOn && livekit.Enabled) { call.Mode = "room"; call.Note("voz nativa do Android: a chamada vai pela sala na VPS de voz"); }   // v7.44
        call.MaxPeople = (await scope.ServiceProvider.GetRequiredService<Entitlements>().For(uid)).Premium ? PremiumMax : FreeMax;
        _calls[call.Id] = call;
        call.Note($"ligou {DeviceLabel(call.Caller.Device)}{(legacy ? " (app antigo)" : "")}{(video ? " com vídeo" : "")}");
        int devices = ChatHub.ConnectionIds(other).Count;
        bool push = await db.PushSubs.AsNoTracking().AnyAsync(x => x.UserId == other && x.Endpoint.StartsWith(PushSender.AppPrefix));
        call.Note($"para {callee.Name}: {devices} aparelho(s) conectado(s){(push ? " + aviso no celular" : "")}");
        await Ring(call, callee, scope.ServiceProvider);
        return new(call, devices, push);
    }

    Call NewCall(int uid, string conn, long conv, bool video, bool legacy, string? device)
    {
        var c = new Call { ConvId = conv, CallerId = uid, Video = video, Legacy = legacy };
        c.Members[uid] = new Member { UserId = uid, State = "joined", Conn = conn, Device = legacy ? "pc" : CleanDevice(device ?? DeviceOf(conn)), JoinedAt = DateTime.UtcNow };
        return c;
    }

    async Task FillCaller(AppDbContext db, Call c, int uid)
    {
        var (name, avatar) = await NameOf(db, uid);
        lock (c) { c.Caller.Name = name; c.Caller.Avatar = avatar; }
    }

    static async Task<(string Name, string Avatar)> NameOf(AppDbContext db, int uid)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == uid).Select(x => x.Username).FirstOrDefaultAsync() ?? "Alguém";
        var p = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == uid);
        return (string.IsNullOrWhiteSpace(p?.DisplayName) ? u : p!.DisplayName, p?.AvatarUrl ?? "");
    }

    async Task<Member> AddMember(AppDbContext db, Call c, int uid, int invitedBy, long conv)
    {
        var (name, avatar) = await NameOf(db, uid);
        var m = new Member { UserId = uid, Name = name, Avatar = avatar, ConvId = conv, InvitedBy = invitedBy == c.CallerId && c.Mode == "p2p" ? 0 : invitedBy };
        lock (c) c.Members[uid] = m;
        return m;
    }

    /// <summary>Toca em todos os aparelhos da pessoa: chamada nova (CallRing), app antigo (DirectRing) e o aviso do Android.</summary>
    async Task Ring(Call c, Member m, IServiceProvider sp)
    {
        var all = ChatHub.ConnectionIds(m.UserId);
        var v2 = all.Where(V2.ContainsKey).ToList();
        if (v2.Count > 0) await hub.Clients.Clients(v2).SendAsync("CallRing", Dto(c, m.UserId));
        var inviter = c.Members.GetValueOrDefault(m.InvitedBy > 0 ? m.InvitedBy : c.CallerId);
        if (c.Mode == "p2p" && m.ConvId > 0)
        {
            var old = all.Where(x => !V2.ContainsKey(x)).ToList();
            if (old.Count > 0) await hub.Clients.Clients(old).SendAsync("DirectRing", m.ConvId, c.CallerId, inviter?.Name ?? "", true);
        }
        Push(c, m, sp, inviter);
    }

    /// <summary>Aviso do celular (Firebase, só dados → a tela de chamada do app) e do navegador (Web Push com Atender/Recusar).</summary>
    void Push(Call c, Member m, IServiceProvider sp, Member? inviter)
    {
        var push = sp.GetRequiredService<PushSender>();
        string from = inviter?.Name ?? "Alguém", title = from + (c.Mode == "room" ? " te chamou para uma chamada em grupo" : " está te ligando");
        int left = Math.Max(5, RingSeconds - (int)(DateTime.UtcNow - m.InvitedAt).TotalSeconds);
        push.SendApp([m.UserId], new AppPush("call", title, "Toque para abrir o VYRON e atender.", "chamadas", $"call-{m.ConvId}", left,
            new Dictionary<string, string> { ["conversationId"] = m.ConvId.ToString(), ["fromUserId"] = (inviter?.UserId ?? c.CallerId).ToString(), ["fromName"] = from, ["fromAvatar"] = inviter?.Avatar is { Length: > 0 and < 300 } av && av.StartsWith('/') ? av : "",
                ["callId"] = c.Id, ["video"] = c.Video ? "1" : "0" }, DataOnly: true));
        // v7.42: navegador com o VYRON fechado (só se a pessoa ligou os avisos do navegador)
        push.SendWeb([m.UserId], new { kind = "call", title, body = c.Video ? "Chamada de vídeo pelo VYRON" : "Chamada pelo VYRON", callId = c.Id, conversationId = m.ConvId,
            url = $"/app/?call={c.Id}", until = DateTimeOffset.UtcNow.AddSeconds(left).ToUnixTimeMilliseconds() }, $"call-{m.ConvId}", left);
    }

    /// <summary>O celular para de tocar (aviso só com dados).</summary>
    void StopPush(IServiceProvider sp, Member m)
    {
        if (m.ConvId <= 0) return;
        sp.GetRequiredService<PushSender>().SendApp([m.UserId], new AppPush("call-end", "", "", "chamadas", $"call-{m.ConvId}", 60,
            new Dictionary<string, string> { ["conversationId"] = m.ConvId.ToString() }, DataOnly: true));
    }

    // ── aparelho tocando / atender / recusar ───────────────────
    public async Task Ringing(int uid, string conn, string callId, string? device = null)
    {
        if (Get(callId) is not { } c) return;
        string dev = device != null ? CleanDevice(device) : DeviceOf(conn); bool changed;
        lock (c) { if (!c.Members.TryGetValue(uid, out var m) || m.State != "ringing") return; changed = m.RingingOn.Add(dev); }
        if (!changed) return;
        c.Note($"tocando {DeviceLabel(dev)}");
        await Update(c);
    }

    public sealed record AnswerResult(bool Ok, string Reason, object? Call);

    public async Task<AnswerResult> Answer(int uid, string conn, string callId, string? device = null)
    {
        if (Get(callId) is not { } c) return new(false, "ended", null);
        Member m; List<string> others; string dev = device != null ? CleanDevice(device) : DeviceOf(conn);
        lock (c)
        {
            if (!c.Members.TryGetValue(uid, out m!)) return new(false, "ended", null);
            if (m.State == "joined") return m.Conn == conn ? new(true, "", null) : new(false, "elsewhere:" + m.Device, null);
            if (m.State != "ringing") return new(false, "ended", null);
            m.State = "joined"; m.Conn = conn; m.Device = dev; m.JoinedAt = DateTime.UtcNow; m.GoneSince = null;
            if (c.State == "ringing") { c.State = "active"; c.AnsweredAt = DateTime.UtcNow; }
            // v7.44: atendeu pelo app Android com voz nativa → a chamada a dois vai para a sala (quem ligou entra nela sozinho)
            if (c.Mode == "p2p" && !c.Legacy && NativeOf(device) && Features.AndroidNativeVoiceOn && livekit.Enabled) { c.Mode = "room"; c.Note("voz nativa do Android: a chamada passou para a sala na VPS de voz"); }
            others = ChatHub.ConnectionIds(uid).Where(x => x != conn).ToList();
        }
        c.Note($"{m.Name} atendeu {DeviceLabel(dev)}");
        // os outros aparelhos da pessoa param de tocar e mostram onde foi atendida
        var v2 = others.Where(V2.ContainsKey).ToList();
        if (v2.Count > 0) await hub.Clients.Clients(v2).SendAsync("CallEnded", new { callId = c.Id, conversationId = m.ConvId, reason = "elsewhere", device = dev });
        var old = others.Where(x => !V2.ContainsKey(x)).ToList();
        if (old.Count > 0 && m.ConvId > 0) await hub.Clients.Clients(old).SendAsync("DirectRing", m.ConvId, c.CallerId, c.Caller.Name, false);
        using (var scope = scopes.CreateScope()) StopPush(scope.ServiceProvider, m);
        await Update(c);
        return new(true, "", Dto(c, uid));
    }

    public async Task Decline(int uid, string conn, string callId, string? device = null)
    {
        if (Get(callId) is not { } c) return;
        Member m; string dev = device != null ? CleanDevice(device) : DeviceOf(conn);
        lock (c) { if (!c.Members.TryGetValue(uid, out m!) || m.State != "ringing") return; m.State = "declined"; }
        c.Note($"{m.Name} recusou {DeviceLabel(dev)}{(device != null ? " (pelo aviso, app fechado)" : "")}");
        await StopRingingOf(c, m, "declined", dev);
        if (c.Members.Count <= 2 || !c.Members.Values.Any(x => x.UserId != c.CallerId && x.State is "ringing" or "joined")) await End(c, "declined", uid);
        else await Update(c);
    }

    /// <summary>Para o toque de uma pessoa em todos os aparelhos (recusou, desistiram, ninguém atendeu).</summary>
    async Task StopRingingOf(Call c, Member m, string reason, string device = "")
    {
        var all = ChatHub.ConnectionIds(m.UserId);
        var v2 = all.Where(V2.ContainsKey).ToList();
        if (v2.Count > 0) await hub.Clients.Clients(v2).SendAsync("CallEnded", new { callId = c.Id, conversationId = m.ConvId, reason, device });
        var old = all.Where(x => !V2.ContainsKey(x)).ToList();
        if (old.Count > 0 && m.ConvId > 0 && c.Mode == "p2p") await hub.Clients.Clients(old).SendAsync("DirectRing", m.ConvId, c.CallerId, c.Caller.Name, false);
        using var scope = scopes.CreateScope(); StopPush(scope.ServiceProvider, m);
    }

    /// <summary>Desligou (botão, fechou a página, a conexão falhou…). reason vem do aparelho e fica no registro.</summary>
    public async Task Hangup(int uid, string conn, string callId, string? reason)
    {
        if (Get(callId) is not { } c) return;
        Member m; string why = Clean(reason);
        lock (c)
        {
            if (!c.Members.TryGetValue(uid, out m!)) return;
            if (m.State == "joined" && m.Conn != null && m.Conn != conn && IsLive(uid, m.Conn)) return;   // outro aparelho seu está na chamada
            if (m.State == "joined") m.State = "left";
        }
        c.Note($"{m.Name} desligou {DeviceLabel(DeviceOf(conn))}{(why.Length > 0 ? " — " + why : "")}");
        int still; lock (c) still = c.Members.Values.Count(x => x.State == "joined");
        if (c.Mode == "p2p" || still < 2 && !c.Members.Values.Any(x => x.State == "ringing") || still == 0)
            await End(c, c.State == "ringing" ? "canceled" : "hangup", uid);
        else
        {
            await Update(c);
            // no grupo quem ligou desligou, mas tem gente: ninguém mais toca por convite dele
        }
    }

    /// <summary>O aparelho reconectou (conexão nova): os sinais voltam a chegar nele.</summary>
    public async Task Resume(int uid, string conn, string callId)
    {
        if (Get(callId) is not { } c) return;
        lock (c)
        {
            if (!c.Members.TryGetValue(uid, out var m) || m.State != "joined") return;
            m.Conn = conn; m.GoneSince = null;
        }
        c.Note("reconectou " + DeviceLabel(DeviceOf(conn)));
        await Update(c);
    }

    public void Note(int uid, string callId, string? what)
    {
        if (Get(callId) is not { } c || !c.Members.TryGetValue(uid, out var m)) return;
        var w = Clean(what); if (w.Length > 0) c.Note(m.Name + ": " + w);
    }

    static string Clean(string? s) { s = (s ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim(); return s.Length > 120 ? s[..120] : s; }

    // ── grupo ──────────────────────────────────────────────────
    public async Task<object> Invite(int uid, string callId, IReadOnlyList<int> userIds)
    {
        if (Get(callId) is not { } c) throw new HubException("A chamada já acabou.");
        lock (c) if (!c.Members.TryGetValue(uid, out var me) || me.State != "joined") throw new HubException("Você não está nesta chamada.");
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var want = userIds.Distinct().Where(x => x != uid).Take(20).ToList();
        var friends = await db.Friendships.AsNoTracking()
            .Where(f => f.Status == "Accepted" && ((f.RequesterUserId == uid && want.Contains(f.AddresseeUserId)) || (f.AddresseeUserId == uid && want.Contains(f.RequesterUserId))))
            .Select(f => f.RequesterUserId == uid ? f.AddresseeUserId : f.RequesterUserId).ToListAsync();
        var inCall = c.Members.Values.Select(x => x.UserId).ToList();
        var blocked = await db.UserBlocks.AsNoTracking().Where(b => (want.Contains(b.BlockerUserId) && inCall.Contains(b.BlockedUserId)) || (inCall.Contains(b.BlockerUserId) && want.Contains(b.BlockedUserId)))
            .Select(b => want.Contains(b.BlockerUserId) ? b.BlockerUserId : b.BlockedUserId).ToListAsync();
        var added = new List<string>(); var skipped = new List<string>();
        foreach (var id in want)
        {
            int count; lock (c) count = c.Members.Values.Count(x => x.State is "joined" or "ringing");
            Member? cur; lock (c) cur = c.Members.GetValueOrDefault(id);
            if (cur is { State: "joined" or "ringing" }) continue;
            if (!friends.Contains(id) || blocked.Contains(id)) { skipped.Add((await NameOf(db, id)).Name + " (só amigos)"); continue; }
            if (count >= c.MaxPeople) { skipped.Add((await NameOf(db, id)).Name + $" (limite de {c.MaxPeople} pessoas)"); continue; }
            if (Of(id).Any(o => o != c && o.Members.TryGetValue(id, out var om) && om.State == "joined")) { skipped.Add((await NameOf(db, id)).Name + " (ocupado)"); continue; }
            long conv = await ConvBetween(db, uid, id);
            Member m;
            if (cur != null) { lock (c) { cur.State = "ringing"; cur.InvitedBy = uid; cur.InvitedAt = DateTime.UtcNow; cur.ConvId = conv; cur.RingingOn.Clear(); cur.Conn = null; } m = cur; }
            else m = await AddMember(db, c, id, uid, conv);
            lock (c) m.InvitedBy = uid;
            bool upgrade; lock (c) { upgrade = c.Mode == "p2p"; c.Mode = "room"; if (c.State == "ringing" && c.Members.Values.Count(x => x.State == "joined") >= 2) c.State = "active"; }
            if (upgrade) c.Note("virou chamada em grupo (sala na VPS de voz)");
            c.Note($"convidou {m.Name}");
            added.Add(m.Name);
            await Ring(c, m, scope.ServiceProvider);
        }
        await Update(c);
        return new { added, skipped, call = Dto(c, uid) };
    }

    static async Task<long> ConvBetween(AppDbContext db, int a0, int b0)
    {
        int a = Math.Min(a0, b0), b = Math.Max(a0, b0);
        var c = await db.DirectConversations.SingleOrDefaultAsync(x => x.User1Id == a && x.User2Id == b);
        if (c == null) { c = new DirectConversation { User1Id = a, User2Id = b }; db.DirectConversations.Add(c); await db.SaveChangesAsync(); }
        return c.Id;
    }

    /// <summary>Passe da sala da chamada em grupo (só quem atendeu).</summary>
    public async Task<object> RoomPass(int uid, string callId, bool native = false)
    {
        if (Get(callId) is not { } c) throw new HubException("A chamada já acabou.");
        lock (c) { if (!c.Members.TryGetValue(uid, out var m) || m.State != "joined") throw new HubException("Atenda a chamada para entrar."); if (c.Mode != "room") throw new HubException("Esta chamada é a dois (direta)."); }
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ent = await scope.ServiceProvider.GetRequiredService<Entitlements>().For(c.CallerId);
        var node = await livekit.PlaceCall(c.Id, ent.Premium) ?? throw new HubException("Os servidores de voz estão cheios ou fora do ar. Tente de novo em instantes.");
        var user = await db.Users.AsNoTracking().FirstAsync(x => x.Id == uid);
        var (name, avatar) = await NameOf(db, uid);
        var mine = await scope.ServiceProvider.GetRequiredService<Entitlements>().For(uid);
        var identity = TrtcController.TrtcId(user.Id, user.Username);
        // v7.44: app Android com voz nativa — o app entra com este passe (microfone, câmera) e a página assiste escondida ("….app")
        var viewer = native ? new { identity = identity + LiveKitService.NativeViewerSuffix, token = livekit.CallViewerToken(node, c.Id, identity, name) } : null;
        return new { url = node.PublicUrl, token = livekit.CallToken(node, c.Id, identity, name, avatar, mine.Camera, mine.Screen), identity, callId = c.Id, ent = mine.ToClient(), viewer };
    }

    // ── sinais P2P (oferta, resposta, ICE…) ────────────────────
    /// <summary>
    /// Para onde vai um sinal da chamada a dois: antes de atender, para todos os aparelhos (como antes);
    /// depois, só para o aparelho que atendeu (e de volta só para o aparelho de quem ligou).
    /// Também entende o app antigo: "hello" de quem recebe = atendeu; "bye" antes de atender = recusou/desistiu.
    /// null = para todas as conexões da pessoa.
    /// </summary>
    public async Task<(bool Drop, List<string>? To)> Route(int uid, string conn, long conv, int other, string kind)
    {
        if (ByConv(conv) is not { } c || c.Mode == "room") return (false, null);   // v7.44: na sala não tem sinais diretos
        Member? me, peer;
        lock (c) { me = c.Members.GetValueOrDefault(uid); peer = c.Members.GetValueOrDefault(other); }
        if (me == null || peer == null) return (false, null);
        if (me.State == "ringing" && kind == "hello")
        {
            var r = await Answer(uid, conn, c.Id, DeviceOf(conn));   // app antigo atendeu
            if (!r.Ok) return (true, null);
        }
        else if (kind == "bye")
        {
            if (me.State == "ringing") { await Decline(uid, conn, c.Id); return (true, null); }
            if (me.State == "joined" && (me.Conn == conn || !IsLive(uid, me.Conn)))
            {
                await Hangup(uid, conn, c.Id, "bye");
                return (false, IsLive(other, peer.Conn) ? new List<string> { peer.Conn! } : null);
            }
            return (true, null);   // "bye" de outro aparelho seu (não o da chamada): não derruba a chamada
        }
        lock (c)
        {
            // um aparelho seu que não é o da chamada mandando sinais: ignora (antes isso podia derrubar a ligação)
            if (me.State == "joined" && me.Conn != null && me.Conn != conn && IsLive(uid, me.Conn)) return (true, null);
            if (me.State == "joined" && me.Conn != conn) { me.Conn = conn; me.GoneSince = null; }
            if (peer.State == "joined" && IsLive(other, peer.Conn)) return (false, new List<string> { peer.Conn! });
        }
        return (false, null);
    }

    // ── fim ────────────────────────────────────────────────────
    async Task Update(Call c)
    {
        var tasks = new List<Task>();
        List<Member> ms; lock (c) ms = c.Members.Values.Where(x => x.State is "joined" or "ringing").ToList();
        foreach (var m in ms)
        {
            var conns = m.State == "joined" && m.Conn != null && IsLive(m.UserId, m.Conn) ? new List<string> { m.Conn } : ChatHub.ConnectionIds(m.UserId).Where(V2.ContainsKey).ToList();
            if (conns.Count > 0) tasks.Add(hub.Clients.Clients(conns).SendAsync("CallUpdate", Dto(c, m.UserId)));
        }
        try { await Task.WhenAll(tasks); } catch (Exception e) { log.LogDebug(e, "CallUpdate"); }
    }

    /// <summary>Acaba a chamada: avisa todo mundo, grava na conversa e guarda o motivo.</summary>
    public async Task End(Call c, string reason, int by, bool notifyCaller = true)
    {
        List<Member> ms;
        lock (c)
        {
            if (c.State == "ended") return;
            c.State = "ended"; c.EndedAt = DateTime.UtcNow; c.EndReason = reason;
            foreach (var m in c.Members.Values) if (m.State == "ringing") m.State = reason == "declined" ? m.State : "missed";
            ms = c.Members.Values.ToList();
        }
        _calls.TryRemove(c.Id, out _);
        if (c.Mode == "room") livekit.ReleaseCall(c.Id);
        c.Note("fim: " + ReasonText(reason));
        try
        {
            using var scope = scopes.CreateScope();
            var sp = scope.ServiceProvider;
            foreach (var m in ms)
            {
                if (m.UserId == by && reason != "timeout") { await SendEnded(m, c, reason == "declined" ? "declined-here" : "hangup-here"); continue; }
                if (m.UserId == c.CallerId && !notifyCaller) continue;
                string forThem = m.UserId == c.CallerId
                    ? reason switch { "timeout" => "noanswer", "declined" => "declined", "offline" => "offline", _ => "hangup" }
                    : m.State == "missed" ? (reason == "offline" || reason == "canceled" ? "canceled" : "missed") : reason == "offline" ? "offline" : "hangup";
                await SendEnded(m, c, forThem);
                if (m.State == "missed") StopPush(sp, m);
            }
            await Record(sp, c, ms, reason);
        }
        catch (Exception e) { log.LogWarning(e, "Fim da chamada {Id}", c.Id); }
        Remember(c);
    }

    async Task SendEnded(Member m, Call c, string reason)
    {
        var all = ChatHub.ConnectionIds(m.UserId);
        var v2 = all.Where(V2.ContainsKey).ToList();
        if (v2.Count > 0) await hub.Clients.Clients(v2).SendAsync("CallEnded", new { callId = c.Id, conversationId = m.ConvId, reason, device = "" });
        if (c.Mode != "p2p" || m.ConvId <= 0) return;
        var old = all.Where(x => !V2.ContainsKey(x)).ToList();
        if (old.Count == 0) return;
        // app antigo: quem estava tocando para de tocar; quem estava na chamada recebe o "bye" de antes
        int peer = c.Members.Keys.FirstOrDefault(k => k != m.UserId);
        if (m.UserId != c.CallerId) await hub.Clients.Clients(old).SendAsync("DirectRing", m.ConvId, c.CallerId, c.Caller.Name, false);
        if (m.State is "joined" or "left" || m.UserId == c.CallerId) await hub.Clients.Clients(old).SendAsync("CallSignal", m.ConvId, peer, "bye", "{\"sid\":\"\"}");
    }

    static string ReasonText(string r) => r switch
    {
        "timeout" => "ninguém atendeu em " + RingSeconds + " s", "declined" => "recusada", "canceled" => "quem ligou desistiu antes de atenderem",
        "hangup" => "desligaram", "offline" => "um dos lados ficou sem conexão", "busy" => "ocupado em outra chamada", _ => r
    };

    /// <summary>Mensagem na conversa: chamada perdida / recusada / duração.</summary>
    async Task Record(IServiceProvider sp, Call c, List<Member> ms, string reason)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var extras = sp.GetRequiredService<MessageExtras>();
        var push = sp.GetRequiredService<PushSender>();
        string kind = c.Video ? "Chamada de vídeo" : "Chamada";
        var rows = new List<(DirectMessage Msg, int NotifyUser)>();
        if (c.Members.Count <= 2)   // v7.44: a dois (direta ou na sala)
        {
            var callee = ms.FirstOrDefault(x => x.UserId != c.CallerId);
            if (callee == null || c.ConvId <= 0) return;
            string text = c.AnsweredAt is DateTime at
                ? $"📞 {kind} · {Dur((c.EndedAt ?? DateTime.UtcNow) - at)}"
                : reason == "declined" ? $"📞 {kind} recusada" : reason == "busy" ? $"📞 {kind} não completada (ocupado)" : $"📞 {kind} perdida";
            rows.Add((new DirectMessage { ConversationId = c.ConvId, SenderUserId = c.CallerId, Type = "Call", Content = text }, c.AnsweredAt == null && reason != "declined" ? callee.UserId : 0));
        }
        else
        {
            int joined = ms.Count(x => x.JoinedAt != null);
            foreach (var m in ms.Where(x => x.UserId != c.CallerId && x.ConvId > 0))
            {
                if (m.JoinedAt == null)
                {
                    var inviter = m.InvitedBy > 0 ? m.InvitedBy : c.CallerId;
                    rows.Add((new DirectMessage { ConversationId = m.ConvId, SenderUserId = inviter, Type = "Call", Content = m.State == "declined" ? "📞 Chamada em grupo recusada" : "📞 Chamada em grupo perdida" }, m.State == "declined" ? 0 : m.UserId));
                }
            }
            if (c.AnsweredAt is DateTime at && c.ConvId > 0)
                rows.Add((new DirectMessage { ConversationId = c.ConvId, SenderUserId = c.CallerId, Type = "Call", Content = $"📞 Chamada em grupo · {joined} pessoas · {Dur((c.EndedAt ?? DateTime.UtcNow) - at)}" }, 0));
        }
        if (rows.Count == 0) return;
        foreach (var r in rows) db.DirectMessages.Add(r.Msg);
        await db.SaveChangesAsync();
        var dtos = await extras.DirectDtos(rows.Select(r => r.Msg).ToList());
        for (int i = 0; i < rows.Count; i++)
        {
            var (msg, notify) = rows[i];
            await hub.Clients.Group($"dm:{msg.ConversationId}").SendAsync("DirectMessageCreated", dtos[i]);
            if (notify <= 0) continue;
            var from = ms.FirstOrDefault(x => x.UserId == msg.SenderUserId)?.Name ?? "Alguém";
            await hub.Clients.Group($"user:{notify}").SendAsync("DirectNotification", new { ConversationId = msg.ConversationId, MessageId = msg.Id, SenderUserId = msg.SenderUserId, SenderName = from, Preview = msg.Content });
            push.SendWeb([notify], new { kind = "missed", title = from, body = msg.Content, conversationId = msg.ConversationId, url = $"/app/#/dm/{msg.ConversationId}" }, $"call-{msg.ConversationId}", 86400);   // v7.42: troca o aviso "está te ligando" do navegador
            push.SendApp([notify], new AppPush("dm", from, msg.Content, "mensagens", $"dm-{msg.ConversationId}", 86400,
                new Dictionary<string, string> { ["conversationId"] = msg.ConversationId.ToString(), ["messageId"] = msg.Id.ToString() }));
        }
    }

    static string Dur(TimeSpan t) => t.TotalSeconds < 60 ? $"{Math.Max(1, (int)t.TotalSeconds)} s" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{(int)t.TotalMinutes} min {t.Seconds} s";

    void Remember(Call c)
    {
        List<string> log; lock (c.Log) log = c.Log.ToList();
        _history.Enqueue(new
        {
            id = c.Id, at = c.CreatedAt, mode = c.Mode, video = c.Video, legacy = c.Legacy, reason = c.EndReason, reasonText = ReasonText(c.EndReason),
            answered = c.AnsweredAt != null, seconds = c.AnsweredAt is DateTime a ? (int)((c.EndedAt ?? DateTime.UtcNow) - a).TotalSeconds : 0,
            people = c.Members.Values.Select(m => new { m.UserId, m.Name, m.State, m.Device }).ToList(), log
        });
        while (_history.Count > 300) _history.TryDequeue(out _);
    }

    /// <summary>Painel /admin › Chamadas: as últimas 300 chamadas com o motivo do fim e o que aconteceu.</summary>
    public object Admin() => new
    {
        active = _calls.Values.Where(c => c.State != "ended").Select(c => new { id = c.Id, at = c.CreatedAt, mode = c.Mode, state = c.State, people = c.Members.Values.Select(m => new { m.UserId, m.Name, m.State, m.Device }).ToList() }).ToList(),
        recent = _history.Reverse().ToList()
    };

    // ── relógio (a cada 2 s) ───────────────────────────────────
    public async Task Sweep()
    {
        var now = DateTime.UtcNow;
        foreach (var c in _calls.Values.ToList())
        {
            try
            {
                if (c.State == "ended") { _calls.TryRemove(c.Id, out _); continue; }
                List<Member> expired; bool callerGone, everyoneGone;
                lock (c)
                {
                    expired = c.Members.Values.Where(m => m.State == "ringing" && (now - m.InvitedAt).TotalSeconds > RingSeconds).ToList();
                    var caller = c.Caller;
                    callerGone = c.State == "ringing" && caller.GoneSince is DateTime g && (now - g).TotalSeconds > 10 && ChatHub.ConnectionIds(c.CallerId).Count == 0;
                    // em andamento: todo mundo sem conexão com o servidor por 2 min (a ligação direta pode continuar sem o servidor por um tempo)
                    everyoneGone = c.State == "active" && c.Members.Values.Where(m => m.State == "joined").All(m => m.GoneSince is DateTime gs && (now - gs).TotalMinutes > 2);
                }
                if (callerGone) { c.Note("quem ligou ficou sem conexão"); await End(c, "offline", c.CallerId); continue; }
                // v7.42: 10 s tocando e nenhum aparelho confirmou → manda o aviso do celular/navegador de novo (uma vez)
                List<Member> again;
                lock (c) again = c.Members.Values.Where(m => m.State == "ringing" && !m.Repushed && m.RingingOn.Count == 0 && (now - m.InvitedAt).TotalSeconds > 10 && (now - m.InvitedAt).TotalSeconds < RingSeconds - 5).ToList();
                foreach (var m in again)
                {
                    lock (c) m.Repushed = true;
                    c.Note($"ninguém confirmou o toque de {m.Name} em 10 s: aviso mandado de novo");
                    using var scope = scopes.CreateScope();
                    Push(c, m, scope.ServiceProvider, c.Members.GetValueOrDefault(m.InvitedBy > 0 ? m.InvitedBy : c.CallerId));
                }
                if (everyoneGone) { await End(c, "offline", 0); continue; }
                if (c.State == "ringing" && expired.Count > 0 && c.Members.Count <= 2) { await End(c, "timeout", 0); continue; }
                foreach (var m in expired)
                {
                    lock (c) m.State = "missed";
                    c.Note($"{m.Name} não atendeu");
                    await StopRingingOf(c, m, "missed");
                    using var scope = scopes.CreateScope();
                    await RecordMissedInvite(scope.ServiceProvider, c, m);
                }
                if (expired.Count > 0)
                {
                    int joined, ringing; lock (c) { joined = c.Members.Values.Count(x => x.State == "joined"); ringing = c.Members.Values.Count(x => x.State == "ringing"); }
                    if (joined < 2 && ringing == 0) await End(c, c.AnsweredAt == null ? "timeout" : "hangup", 0);
                    else await Update(c);
                }
                // passou muito tempo: limpeza de segurança (12 h)
                if ((now - c.CreatedAt).TotalHours > 12) await End(c, "hangup", 0);
            }
            catch (Exception e) { log.LogWarning(e, "Relógio da chamada {Id}", c.Id); }
        }
    }

    async Task RecordMissedInvite(IServiceProvider sp, Call c, Member m)
    {
        if (m.ConvId <= 0) return;
        var db = sp.GetRequiredService<AppDbContext>();
        int inviter = m.InvitedBy > 0 ? m.InvitedBy : c.CallerId;
        var msg = new DirectMessage { ConversationId = m.ConvId, SenderUserId = inviter, Type = "Call", Content = "📞 Chamada em grupo perdida" };
        db.DirectMessages.Add(msg); await db.SaveChangesAsync();
        var dto = (await sp.GetRequiredService<MessageExtras>().DirectDtos([msg]))[0];
        await hub.Clients.Group($"dm:{m.ConvId}").SendAsync("DirectMessageCreated", dto);
        var from = c.Members.GetValueOrDefault(inviter)?.Name ?? "Alguém";
        await hub.Clients.Group($"user:{m.UserId}").SendAsync("DirectNotification", new { ConversationId = m.ConvId, MessageId = msg.Id, SenderUserId = inviter, SenderName = from, Preview = msg.Content });
        lock (c) m.ConvId = -m.ConvId;   // já gravou: o fim da chamada não grava de novo
    }

    /// <summary>v7.42: "Testar chamada" — o seu próprio celular toca como uma ligação de verdade (dá tempo de bloquear a tela).</summary>
    public void TestCall(int uid, string name, int delaySeconds)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(delaySeconds, 0, 30)));
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<PushSender>().SendApp([uid], new AppPush("call", "Teste do VYRON está te ligando", "Toque para abrir o VYRON.", "chamadas", "call-0", 30,
                new Dictionary<string, string> { ["conversationId"] = "999999999", ["fromUserId"] = "0", ["fromName"] = "Teste do VYRON", ["callId"] = "test-" + Guid.NewGuid().ToString("N")[..8], ["video"] = "0" }, DataOnly: true));
        });
    }

    /// <summary>App antigo parou de chamar (RingDirect false): antes de atenderem = desistiu.</summary>
    public async Task LegacyStop(int uid, long conv)
    {
        if (ByConv(conv) is not { } c || c.CallerId != uid || c.State != "ringing") return;
        await End(c, "canceled", uid);
    }
}

/// <summary>v7.39: relógio da central de chamadas (tempo de toque, quem ligou caiu, limpeza).</summary>
public sealed class CallSweeper(CallCenter calls) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        while (!stop.IsCancellationRequested)
        {
            try { await calls.Sweep(); } catch { }
            try { await Task.Delay(2000, stop); } catch (OperationCanceledException) { break; }
        }
    }
}
