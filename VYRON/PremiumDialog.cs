using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>v6.0: plano atual da pessoa (o servidor manda; ele confere de novo em tudo).</summary>
/// <summary>v6.3: "Ocultar meu IP nas chamadas de DM" — salvo na conta e liberado pelo plano (o servidor confere).</summary>
internal static class PrivacyState
{
    public static bool HideIp { get; private set; }
    public static bool Allowed { get; private set; } = true;

    public static async Task RefreshAsync(ApiClient api)
    {
        try
        {
            var j = await api.Privacy();
            if (j == null) { HideIp = AppSettings.Current.HideIpAlways; return; }   // servidor antigo: vale a opção local
            Allowed = j["allowed"]?.GetValue<bool>() ?? true;
            HideIp = j["hideIp"]?.GetValue<bool>() ?? false;
            // quem já usava a opção local (antes da v6.3) e tem o plano: leva para a conta uma vez
            if (!HideIp && Allowed && AppSettings.Current.HideIpAlways) { await api.SetPrivacy(true); HideIp = true; }
        }
        catch { }
    }

    public static async Task<string?> SetAsync(ApiClient api, bool on)
    {
        try { await api.SetPrivacy(on); HideIp = on; return null; }
        catch (Exception ex) { return ex.Message; }
    }
}

internal static class PlanState
{
    public static PlanInfo Current { get; private set; } = new();
    public static bool PlansOn { get; private set; }
    public static event Action? Changed;

    public static void Apply(PlanInfo p) { Current = p; PlansOn = p.PlansOn; Changed?.Invoke(); }

    public static async Task RefreshAsync(ApiClient api)
    {
        try
        {
            var j = await api.BillingMe();
            if (j?["me"] is JsonNode me)
            {
                var p = System.Text.Json.JsonSerializer.Deserialize<PlanInfo>(me.ToJsonString(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                if (p != null) Apply(p);
            }
        }
        catch { /* servidor antigo: sem planos */ }
    }
}

/// <summary>
/// v6.0 — Janela dos planos (ícone 💎 na barra de servidores): o que cada plano libera, comprar o Premium
/// (abre o Mercado Pago no navegador: PIX, cartão ou boleto) e os seus pagamentos ("Já paguei" confere na hora).
/// </summary>
internal sealed class PremiumDialog : ModernModal
{
    readonly ApiClient _api;
    readonly FlowLayoutPanel _flow = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = ModernTheme.Bg };

    public PremiumDialog(ApiClient api) : base("Planos do VYRON", "Premium: transmita e assista em alta qualidade.", 620)
    {
        _api = api;
        Body.Controls.Add(_flow);
        AddFooterButton("Fechar", ButtonKind.Secondary, DialogResult.Cancel);
        SetBodyHeight(470);
        DarkWindow.DarkScroll(_flow);
        Shown += async (_, _) => await LoadAsync();
    }

    static string Brl(decimal v) => v.ToString("C", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

    Label Text_(string text, float size = 10f, bool bold = false, Color? color = null, int width = 570) => new()
    {
        Text = text, AutoSize = true, MaximumSize = new Size(width, 0), Font = bold ? ModernTheme.Bold(size) : ModernTheme.F(size),
        ForeColor = color ?? ModernTheme.TextNormal, BackColor = Color.Transparent, Margin = new Padding(0, 4, 0, 4)
    };

    static string Perks(JsonNode? t, string fallbackUpload)
    {
        if (t == null) return "";
        string q = ((string?)t["maxQuality"] ?? "").Replace("p", "p • ") + " fps";
        int up = (int?)t["maxUploadMB"] ?? 0;
        return string.Join("\n", new[]
        {
            ((bool?)t["camera"] == true ? "✔ " : "✖ ") + "Ligar a câmera",
            ((bool?)t["screen"] == true ? "✔ " : "✖ ") + "Transmitir a tela até " + q,
            ((bool?)t["watchHQ"] == true ? "✔ " : "✖ ") + "Assistir telas em alta qualidade",
            "✔ Arquivos até " + (up > 0 ? up + " MB" : fallbackUpload),
            ((bool?)t["themes"] == true ? "✔ " : "✖ ") + "Visual personalizado (cores e fonte do app e da web)",   // v6.1
            ((bool?)t["hideIp"] == true ? "✔ " : "✖ ") + "Ocultar o IP em todas as chamadas de DM"   // v6.3
        });
    }

    async Task LoadAsync()
    {
        _flow.Controls.Clear();
        _flow.Controls.Add(Text_("Carregando...", color: ModernTheme.Muted));
        var b = await _api.BillingMe();
        if (IsDisposed) return;
        _flow.Controls.Clear();
        if (b == null) { _flow.Controls.Add(Text_("Não foi possível carregar os planos agora.", color: ModernTheme.Red)); return; }
        var me = b["me"];
        bool premium = (bool?)me?["premium"] == true && (bool?)b["plansOn"] == true;
        var until = (DateTime?)me?["premiumUntil"];
        _flow.Controls.Add(Text_(premium && until != null ? $"💎 Você é Premium até {until.Value.ToLocalTime():dd/MM/yyyy}. Comprar de novo soma os dias." : "Você está no plano Grátis.", 11f, true, premium ? Color.FromArgb(190, 160, 255) : ModernTheme.Text));
        string upload = ServerLimits.Mb(ServerLimits.MaxUploadBytes);

        _flow.Controls.Add(Text_("Grátis", 12f, true, ModernTheme.Text));
        _flow.Controls.Add(Text_(Perks(b["free"], upload) + "\nSalas de voz quando há lugar nos servidores (o Premium tem prioridade). Câmera e tela no servidor do VYRON quando houver capacidade.", color: ModernTheme.Interactive));
        _flow.Controls.Add(Text_("💎 Premium", 12f, true, Color.FromArgb(190, 160, 255)));
        _flow.Controls.Add(Text_(Perks(b["premium"], upload) + "\n✔ Prioridade nas salas de voz: entra mesmo quando os servidores estão cheios\nTransmite e assiste em alta qualidade, também quando a sala vai para o Tencent.", color: ModernTheme.TextNormal));

        bool purchasable = (bool?)b["purchasable"] == true;
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent, Margin = new Padding(0, 6, 0, 6) };
        void offer(string key, string label)
        {
            if (b[key] is not JsonNode o) return;
            decimal price = (decimal?)o["price"] ?? 0;
            var btn = new ModernButton($"{label} • {Brl(price)}", ButtonKind.Primary) { Width = 230, Height = 42, Enabled = purchasable, Margin = new Padding(0, 0, 10, 0) };
            btn.ClickBusy(async () =>
            {
                try
                {
                    var url = await _api.BillingCheckout(key);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                    ModernDialog.ShowInfo(this, "Mercado Pago", "Abrimos o pagamento no seu navegador (PIX, cartão ou boleto).\n\nDepois de pagar, o Premium liga sozinho em instantes. Se demorar, volte aqui e clique em \"Já paguei\".");
                    await LoadAsync();
                }
                catch (Exception ex) { ModernDialog.ShowError(this, "Premium", ex.Message); }
            }, "Abrindo...");
            buttons.Controls.Add(btn);
        }
        offer("monthly", "Mensal (30 dias)");
        offer("annual", "Anual (365 dias)");
        if (buttons.Controls.Count > 0) _flow.Controls.Add(buttons);
        _flow.Controls.Add(Text_(purchasable ? "Pagamento pelo Mercado Pago. Aprovado, o Premium liga sozinho." : "Pagamentos ainda não liberados neste servidor.", 9f, color: ModernTheme.Muted));

        if (b["serverTencent"] is JsonNode st)
        {
            _flow.Controls.Add(Text_("🖥️ Servidor com Tencent próprio", 11f, true, ModernTheme.Text));
            _flow.Controls.Add(Text_("Dono de servidor? Use o seu próprio Tencent e as salas do seu servidor rodam 100% no Tencent, pagas por você. Configure pela versão web (Configurações do servidor → Tencent próprio)" +
                ((bool?)b["serverTencentRequiresPremium"] == true ? " — precisa do Premium." : ".") + "\n" + Perks(st, upload), 9.5f, color: ModernTheme.Interactive));
        }

        if (b["payments"] is JsonArray pays && pays.Count > 0)
        {
            _flow.Controls.Add(Text_("Seus pagamentos", 11f, true, ModernTheme.Text));
            foreach (var p in pays)
            {
                if (p == null) continue;
                int id = (int?)p["id"] ?? 0; string status = (string?)p["status"] ?? "";
                bool admin = (bool?)p["admin"] == true;
                var row = new FlowLayoutPanel { AutoSize = true, BackColor = Color.Transparent, Margin = new Padding(0) };
                var when = ((DateTime?)p["createdAt"])?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "";
                var label = admin ? $"{when} • cortesia ({(int?)p["days"]} dias)" : $"{when} • {((string?)p["plan"] == "annual" ? "Anual" : "Mensal")} • {Brl((decimal?)p["amount"] ?? 0)} • {StatusText(status)}";
                row.Controls.Add(Text_(label, 9.5f, color: ModernTheme.TextNormal, width: 440));
                if (status is "pending" or "in_process")
                {
                    var chk = new ModernButton("Já paguei", ButtonKind.Secondary) { Height = 28, Width = 100 };
                    chk.ClickBusy(async () =>
                    {
                        try
                        {
                            var s = await _api.BillingCheck(id);
                            if (s == "approved") { ModernDialog.ShowInfo(this, "Premium", "Pagamento aprovado! O Premium já está ligado."); await PlanState.RefreshAsync(_api); }
                            else ModernDialog.ShowInfo(this, "Premium", $"Ainda não aprovado ({StatusText(s)}). PIX costuma levar alguns segundos.");
                            await LoadAsync();
                        }
                        catch (Exception ex) { ModernDialog.ShowError(this, "Premium", ex.Message); }
                    }, "Conferindo...");
                    row.Controls.Add(chk);
                }
                _flow.Controls.Add(row);
            }
        }
    }

    static string StatusText(string s) => s switch
    {
        "approved" => "aprovado", "pending" => "aguardando", "in_process" => "em análise", "granted" => "cortesia",
        "rejected" => "recusado", "cancelled" => "cancelado", "refunded" => "estornado", "charged_back" => "contestado", _ => s
    };
}
