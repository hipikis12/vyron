using System.Net;
using System.Net.Mail;
using System.Text;

namespace Vyron.Server.Services;

/// <summary>
/// v6.4 — Envio de e-mail (esqueci a senha e avisos de segurança) por SMTP.
/// Padrão das 3 VPS: o Postfix da própria VPS do servidor, só para envio, escutando só em localhost (porta 25, sem senha),
/// assinando com DKIM. Também funciona com um serviço de envio (Brevo, Amazon SES...): Mail__Host, Mail__Port=587, Mail__User,
/// Mail__Password e Mail__Ssl=true. Sem Mail__From configurado, o "esqueci a senha" fica desligado.
/// </summary>
public sealed class Mailer(IConfiguration cfg, ILogger<Mailer> log)
{
    public bool Configured => !string.IsNullOrWhiteSpace(cfg["Mail:From"]);
    string Host => cfg["Mail:Host"] is { Length: > 0 } h ? h : "127.0.0.1";
    int Port => cfg.GetValue<int?>("Mail:Port") ?? 25;

    /// <summary>Envia sem travar quem pediu (falha só vai para o log — nunca revela se a conta existe).</summary>
    public void SendInBackground(string to, string subject, string text, string html) =>
        _ = Task.Run(async () =>
        {
            try { await Send(to, subject, text, html); }
            catch (Exception ex) { log.LogWarning("E-mail não enviado ({Erro})", ex.Message); }
        });

    public async Task Send(string to, string subject, string text, string html)
    {
        if (!Configured) throw new InvalidOperationException("E-mail não configurado (Mail__From).");
        using var msg = new MailMessage { From = new MailAddress(cfg["Mail:From"]!), Subject = subject, SubjectEncoding = Encoding.UTF8, BodyEncoding = Encoding.UTF8 };
        msg.To.Add(new MailAddress(to));
        msg.Body = text;
        msg.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, "text/html"));
        msg.Headers.Add("Auto-Submitted", "auto-generated");
        using var smtp = new SmtpClient(Host, Port) { EnableSsl = cfg.GetValue<bool?>("Mail:Ssl") ?? false, DeliveryMethod = SmtpDeliveryMethod.Network, Timeout = 20000 };
        if (cfg["Mail:User"] is { Length: > 0 } user) smtp.Credentials = new NetworkCredential(user, cfg["Mail:Password"] ?? "");
        await smtp.SendMailAsync(msg);
    }

    /// <summary>Modelo simples (texto + HTML) com a cara do VYRON.</summary>
    public static (string Text, string Html) Template(string title, string body, string? buttonText = null, string? buttonUrl = null, string? footer = null)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var text = title + "\n\n" + body + (buttonUrl != null ? "\n\n" + buttonUrl : "") + (footer != null ? "\n\n" + footer : "") + "\n\n— Equipe VYRON";
        var html = "<!doctype html><html lang=\"pt-BR\"><body style=\"margin:0;background:#0e0f12;font-family:Segoe UI,Arial,sans-serif;color:#dbdee1\">" +
            "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td align=\"center\" style=\"padding:32px 16px\">" +
            "<table role=\"presentation\" width=\"520\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:520px;background:#1a1b1f;border-radius:14px;padding:28px\">" +
            "<tr><td style=\"font-size:22px;font-weight:800;letter-spacing:.12em;color:#e5222e\">VYRON</td></tr>" +
            "<tr><td style=\"padding-top:18px;font-size:19px;font-weight:700;color:#f2f3f5\">" + E(title) + "</td></tr>" +
            "<tr><td style=\"padding-top:10px;font-size:15px;line-height:1.5;white-space:pre-line\">" + E(body) + "</td></tr>" +
            (buttonUrl != null ? "<tr><td style=\"padding-top:22px\"><a href=\"" + E(buttonUrl) + "\" style=\"display:inline-block;background:#e5222e;color:#fff;text-decoration:none;font-weight:700;padding:12px 22px;border-radius:8px\">" + E(buttonText ?? "Abrir") + "</a></td></tr>" +
                "<tr><td style=\"padding-top:14px;font-size:12px;color:#8e939e;word-break:break-all\">Se o botão não funcionar, copie este endereço no navegador:<br>" + E(buttonUrl) + "</td></tr>" : "") +
            (footer != null ? "<tr><td style=\"padding-top:22px;font-size:12px;color:#8e939e\">" + E(footer) + "</td></tr>" : "") +
            "</table></td></tr></table></body></html>";
        return (text, html);
    }
}
