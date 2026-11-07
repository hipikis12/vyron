using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v7.31 — Lojas nos servidores: os botões dos cartões (Comprar, Marcar como vendido, Fechar ticket, Termos da loja),
/// o aviso de ticket fechado (convite para avaliar) e as janelas 🛍️ Minhas compras / 🛍️ Loja do servidor (a mesma tela da web).
/// O VYRON não cobra nem recebe nada: o pagamento é combinado direto com a loja, no ticket.
/// </summary>
public sealed partial class ChatHomeForm
{
    void InitShop() => _view.CardActionRequested += async (id, action) => await CardAction(id, action);

    void RegisterShopHandlers(HubConnection hub)
    {
        hub.On<JsonElement>("ShopTicketClosed", d => BeginInvoke(new Action(() =>
        {
            try
            {
                bool sold = d.TryGetProperty("sold", out var s) && s.ValueKind == JsonValueKind.True;
                string server = d.TryGetProperty("serverName", out var n) ? n.GetString() ?? "" : "";
                string product = d.TryGetProperty("product", out var p) ? p.GetString() ?? "" : "";
                if (sold && ModernDialog.Confirm(this, "Como foi a compra?", $"O seu pedido {product} em {server} foi concluído. Quer avaliar a loja? A avaliação ajuda outras pessoas a comprarem com segurança.", "Avaliar"))
                    ArsenalForm.OpenPurchases(this);
            }
            catch { }
        })));
        // v7.32: confiança das lojas — avisos da equipe do VYRON e do anti-golpe
        static string Txt(JsonElement d, string k) => d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        hub.On<JsonElement>("ScamWarning", d => BeginInvoke(new Action(() => { var t = Txt(d, "text"); if (t.Length > 0) ModernDialog.ShowError(this, "Cuidado", t); })));
        hub.On<JsonElement>("ShopScamAlert", d => BeginInvoke(new Action(() => { var t = Txt(d, "text"); if (t.Length > 0) ModernDialog.ShowError(this, "Alerta da equipe do VYRON", t); })));
        hub.On<JsonElement>("ShopDelivered", d => BeginInvoke(new Action(() => ModernDialog.ShowInfo(this, "Entrega", "📦 Sua entrega de " + Txt(d, "product") + " chegou. Veja no ticket (botão Ver entrega) ou em 🛍️ Minhas compras."))));   // v7.33
        hub.On<JsonElement>("ShopRestock", d => BeginInvoke(new Action(() => ModernDialog.ShowInfo(this, "Avise-me", "🔔 " + Txt(d, "name") + " " + Txt(d, "reason") + " em " + Txt(d, "shop") + " — " + Txt(d, "price")))));   // v7.33
        hub.On<JsonElement>("ShopReferralReward", d => BeginInvoke(new Action(() => ModernDialog.ShowInfo(this, "Indicação", "📣 Alguém que você indicou comprou em " + Txt(d, "server") + " — você ganhou " + (d.TryGetProperty("pearls", out var pp) && pp.TryGetInt32(out var pv) ? pv : 0) + " pérolas!"))));   // v7.34
        hub.On<JsonElement>("ShopDisputeUpdated", d => BeginInvoke(new Action(() => ModernDialog.ShowInfo(this, "Disputa resolvida", "A equipe do VYRON resolveu a disputa: " + Txt(d, "resolution")))));
        hub.On<JsonElement>("ShopVerificationDecided", d => BeginInvoke(new Action(() =>
        {
            bool ok = d.TryGetProperty("approved", out var a) && a.ValueKind == JsonValueKind.True;
            var note = Txt(d, "note");
            ModernDialog.ShowInfo(this, "Selo da loja", ok ? "Sua loja agora é verificada ✔" : "O pedido de selo foi recusado" + (note.Length > 0 ? ": " + note : "."));
        })));
    }

    async Task CardAction(long id, string action)
    {
        if (action == "dispute" && !ModernDialog.Confirm(this, "Abrir disputa", "A conversa deste ticket fica guardada como prova e a equipe do VYRON é avisada para mediar. Use quando houver golpe, cobrança indevida ou produto não entregue.", "Abrir disputa", danger: true)) return;   // v7.32
        if (action == "close" && !ModernDialog.Confirm(this, "Fechar ticket", "A conversa fica guardada em \"Minhas compras\" e o canal do ticket some. Fechar?", "Fechar ticket", danger: true)) return;
        try
        {
            var r = await _api.CardAction(id, action);
            if (action == "reveal")   // v7.33: entrega (só o comprador) — também vai para a área de transferência
            {
                var text = r?["text"]?.GetValue<string>() ?? "";
                try { Clipboard.SetText(text); } catch { }
                ModernDialog.ShowInfo(this, "Sua entrega (já copiada)", text);
                return;
            }
            if (action == "ref")   // v7.34: convite de indicação (o link já vai para a área de transferência)
            {
                var code = r?["code"]?.GetValue<string>() ?? "";
                var link = ClientSession.ServerUrl.TrimEnd('/') + "/app/#/entrar/" + Uri.EscapeDataString(code);
                try { Clipboard.SetText(link); } catch { }
                ModernDialog.ShowInfo(this, "📣 Indicar esta loja", "Seu link (já copiado):\n" + link + "\n\nCódigo do convite: " + code + "\n\nQuando alguém entrar por ele e fizer a primeira compra nesta loja, você ganha " + (r?["pearls"]?.GetValue<int>() ?? 0) + " pérolas (até 10 indicações por mês).");
                return;
            }
            if (action == "watch") { ModernDialog.ShowInfo(this, "Avise-me", r?["watching"]?.GetValue<bool>() == true ? "Pronto! Você recebe um aviso quando voltar ao estoque ou baixar de preço." : "Aviso desligado."); return; }
            if (action == "terms")
            {
                ModernDialog.ShowInfo(this, "Termos da loja — " + (r?["name"]?.GetValue<string>() ?? ""), r?["text"]?.GetValue<string>() ?? "");
                return;
            }
            if (r?["openChannelId"]?.GetValue<int>() is int ch && r["serverId"]?.GetValue<int>() is int sid) await OpenShopTicket(sid, ch);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Loja", ex.Message); }
    }

    async Task OpenShopTicket(int serverId, int channelId)
    {
        if (_homeMode || _server?.Id != serverId)
        {
            var s = _serverList.FirstOrDefault(x => x.Id == serverId);
            if (s == null) { await LoadServers(serverId); s = _serverList.FirstOrDefault(x => x.Id == serverId); }
            if (s != null && (_homeMode || _server?.Id != serverId)) await SelectServer(s);
        }
        await LoadChannels(serverId, false);
        var c = (await _api.Channels(serverId)).FirstOrDefault(x => x.Id == channelId);
        if (c == null) return;
        if (c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase)) await OpenChannel(c);   // v7.34: chamada do ticket / live de vendas
        else await OpenText(c);
    }
}
