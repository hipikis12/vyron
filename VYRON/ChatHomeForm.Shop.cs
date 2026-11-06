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
    }

    async Task CardAction(long id, string action)
    {
        if (action == "close" && !ModernDialog.Confirm(this, "Fechar ticket", "A conversa fica guardada em \"Minhas compras\" e o canal do ticket some. Fechar?", "Fechar ticket", danger: true)) return;
        try
        {
            var r = await _api.CardAction(id, action);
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
        if (c != null) await OpenText(c);
    }
}
