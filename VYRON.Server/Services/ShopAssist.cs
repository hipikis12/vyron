using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.34 — Lojas, fase 4: atendimento automático no ticket e o tempo da primeira resposta da equipe (painel da loja).
///  • A loja escreve as perguntas frequentes ("P: ..." / "R: ..."). Quando a loja está FECHADA, ou ninguém da equipe respondeu nos
///    últimos 10 min, a mensagem do cliente recebe uma resposta automática:
///    – com a chave da IA do VYRON (Ai__AnthropicKey em /etc/vyron.env): a IA responde SÓ com base nas perguntas frequentes e nos
///      dados do produto; se não souber, diz que a equipe vai responder. Vai para a IA só o texto do cliente (sem nome nem usuário).
///    – sem a chave: a pergunta frequente mais parecida (por palavras).
///  • No máximo 1 resposta a cada 2 min e 10 por ticket; limite de 500 respostas com IA por dia no VYRON inteiro.
///  • A resposta aparece como "🤖 Resposta automática" — nunca se passa por uma pessoa.
/// </summary>
public static class ShopAssist
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    static int _aiToday; static string _aiDay = "";
    static readonly object Gate = new();

    static bool TakeAiBudget()
    {
        lock (Gate)
        {
            var d = DateTime.UtcNow.ToString("yyyy-MM-dd");
            if (d != _aiDay) { _aiDay = d; _aiToday = 0; }
            if (_aiToday >= 500) return false;
            _aiToday++; return true;
        }
    }

    /// <summary>Depois de uma mensagem num canal (sem segurar o envio): primeira resposta da equipe e atendimento automático.</summary>
    public static void After(IServiceScopeFactory scopes, int channelId, int userId, string content)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sp = scope.ServiceProvider;
                var db = sp.GetRequiredService<AppDbContext>();
                var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.ChannelId == channelId && x.Status == "open");
                if (t == null) return;
                var perms = sp.GetRequiredService<ServerPermissionService>();
                bool staff = userId != t.CustomerUserId && await perms.Has(t.ServerId, userId, Perm.ManageMessages);
                if (staff) { if (t.FirstReplyAt == null) { t.FirstReplyAt = DateTime.UtcNow; await db.SaveChangesAsync(); } return; }
                if (userId != t.CustomerUserId) return;
                var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == t.ServerId);
                if (s == null || !s.Enabled || !s.AssistantEnabled || s.FaqText.Trim().Length == 0) return;
                if (t.AssistantReplies >= 10 || (t.LastAssistantAt is DateTime la && DateTime.UtcNow - la < TimeSpan.FromMinutes(2))) return;
                // loja aberta e a equipe falou há pouco → deixa com as pessoas
                if (s.IsOpen)
                {
                    var cut = DateTime.UtcNow.AddMinutes(-10);
                    var recent = await db.Messages.AsNoTracking().Where(m => m.ChannelId == channelId && m.CreatedAt > cut && m.UserId != t.CustomerUserId && m.UserId > 0).Select(m => m.UserId).Distinct().ToListAsync();
                    if (recent.Count > 0) return;
                    if (DateTime.UtcNow - t.CreatedAt < TimeSpan.FromMinutes(3) && t.FirstReplyAt == null) return;   // dá um tempinho para a equipe ver o ticket
                }
                var product = t.ProductId is int pid ? await db.ShopProducts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid) : null;
                var cfg = sp.GetRequiredService<IConfiguration>();
                string? answer = null;
                var key = (cfg["Ai:AnthropicKey"] ?? "").Trim();
                if (key.Length > 20 && TakeAiBudget()) answer = await Ai(key, (cfg["Ai:AnthropicModel"] ?? "").Trim() is { Length: > 0 } mdl ? mdl : "claude-haiku-5-5", s, product, content);
                answer ??= Faq(s.FaqText, content);
                if (string.IsNullOrWhiteSpace(answer)) answer = s.IsOpen ? "Recebemos sua mensagem! Alguém da equipe da loja responde por aqui em breve." : "A loja está fechada agora" + (s.Hours.Length > 0 ? " (atendimento: " + s.Hours + ")" : "") + ". Sua mensagem fica aqui e a equipe responde assim que voltar.";
                t.AssistantReplies++; t.LastAssistantAt = DateTime.UtcNow; await db.SaveChangesAsync();
                var msg = new Message { ChannelId = channelId, UserId = 0, WebhookId = 0, BotName = (s.Name.Length > 0 ? s.Name : "Loja") + " • resposta automática", Type = "Text", Content = "🤖 " + answer.Trim() };
                db.Messages.Add(msg); await db.SaveChangesAsync();
                var chat = ActivatorUtilities.CreateInstance<Controllers.ChatController>(sp);
                await sp.GetRequiredService<IHubContext<ChatHub>>().Clients.Group($"channel:{channelId}").SendAsync("MessageCreated", await chat.Dto(msg));
            }
            catch { }
        });
    }

    static IEnumerable<(string Q, string A)> Pairs(string faq)
    {
        string? q = null; var a = new StringBuilder();
        foreach (var raw in faq.Replace("\r", "").Split('\n'))
        {
            var l = raw.Trim();
            if (l.StartsWith("P:", StringComparison.OrdinalIgnoreCase)) { if (q != null && a.Length > 0) yield return (q, a.ToString().Trim()); q = l[2..].Trim(); a.Clear(); }
            else if (l.StartsWith("R:", StringComparison.OrdinalIgnoreCase)) a.Append(l[2..].Trim()).Append('\n');
            else if (q != null && a.Length > 0 && l.Length > 0) a.Append(l).Append('\n');
        }
        if (q != null && a.Length > 0) yield return (q, a.ToString().Trim());
    }

    static HashSet<string> Words(string s)
    {
        var n = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in n) { if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue; sb.Append(char.IsLetterOrDigit(c) ? c : ' '); }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3).ToHashSet();
    }

    /// <summary>Sem IA: a pergunta frequente com mais palavras em comum (pelo menos 2).</summary>
    public static string? Faq(string faq, string question)
    {
        var w = Words(question); if (w.Count == 0) return null;
        (string A, int Score) best = ("", 0);
        foreach (var (q, a) in Pairs(faq)) { int sc = Words(q).Count(w.Contains); if (sc > best.Score) best = (a, sc); }
        return best.Score >= 2 || (best.Score == 1 && w.Count <= 3) ? best.A : null;
    }

    static async Task<string?> Ai(string key, string model, ShopSettings s, ShopProduct? p, string question)
    {
        try
        {
            var system = "Você é o atendimento automático de uma loja dentro do VYRON (um app de conversa). Responda em português do Brasil, em até 3 frases, " +
                         "APENAS com base nas PERGUNTAS FREQUENTES e nos DADOS DO PRODUTO abaixo. Se a resposta não estiver ali, diga que a equipe da loja vai responder no ticket. " +
                         "Nunca invente preço, prazo, desconto, chave Pix ou link de pagamento; nunca peça senha nem dados pessoais; diga que o pagamento é combinado só neste ticket.\n\n" +
                         "LOJA: " + s.Name + (s.Hours.Length > 0 ? " (atendimento: " + s.Hours + ")" : "") + (s.IsOpen ? "" : " — FECHADA agora") + "\n" +
                         (p != null ? "DADOS DO PRODUTO: " + p.Name + " — R$ " + (p.PriceCents / 100m).ToString("0.00") + (p.Description.Length > 0 ? " — " + p.Description : "") + "\n" : "") +
                         "PERGUNTAS FREQUENTES:\n" + (s.FaqText.Length > 6000 ? s.FaqText[..6000] : s.FaqText);
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { model, max_tokens = 250, system, messages = new[] { new { role = "user", content = question.Length > 1500 ? question[..1500] : question } } }), Encoding.UTF8, "application/json")
            };
            req.Headers.Add("x-api-key", key);
            req.Headers.Add("anthropic-version", "2023-06-01");
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return null;
            var body = await res.Content.ReadAsStringAsync();
            var text = string.Concat((JsonNode.Parse(body)?["content"] as JsonArray ?? new JsonArray()).Select(c => (string?)c?["text"] ?? "")).Trim();
            return text.Length == 0 ? null : (text.Length > 1200 ? text[..1200] : text);
        }
        catch { return null; }
    }
}
