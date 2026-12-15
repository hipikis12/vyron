using System.IO;
namespace Vyron;

/// <summary>
/// v5.8 — Contas antigas sem e-mail: alguns segundos depois de abrir o app, pergunta se a pessoa quer cadastrar
/// (no máximo uma vez por semana neste computador). Também dá para fazer em Configurações › Minha conta.
/// </summary>
public sealed partial class ChatHomeForm
{
    void InitAccountReminder()
    {
        Shown += async (_, _) =>
        {
            try
            {
                await Task.Delay(6000);
                if (IsDisposed || _appClosing) return;
                var file = Path.Combine(AppPaths.LocalAppData, "VYRON", $"email-lembrete-{ClientSession.UserId}.txt");
                if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(7)) return;
                var acc = await _api.Account();
                if (IsDisposed) return;
                if (!string.IsNullOrWhiteSpace(acc.Email)) { await EmailCheckReminder(acc, file); return; }   // v7.16
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, DateTime.UtcNow.ToString("o"));
                if (!ModernDialog.Confirm(this, "Adicione um e-mail à sua conta",
                    "Sua conta ainda não tem e-mail. Com ele fica mais fácil recuperar o acesso se você esquecer a senha.\n\nVocê também pode fazer isso depois em Configurações › Minha conta.", "Adicionar agora")) return;
                using var d = new SettingsDialog.EmailDialog("");
                if (d.ShowModal(this) == DialogResult.OK) ModernDialog.ShowInfo(this, "E-mail", "Pronto! O e-mail foi salvo na sua conta.");
            }
            catch (Exception ex) { ErrorReporter.Crumb("conta", "lembrete de e-mail: " + ex.Message); }
        };
    }

    /// <summary>v7.16: e-mail com problema (domínio que não recebe, digitação, descartável) → pede para corrigir;
    /// e-mail ainda não confirmado → oferece mandar o link de novo. No máximo uma vez por semana neste computador.</summary>
    async Task EmailCheckReminder(AccountInfo acc, string file)
    {
        bool issue = !string.IsNullOrWhiteSpace(acc.EmailIssue);
        if (!issue && (acc.EmailConfirmed || !acc.EmailCanConfirm)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, DateTime.UtcNow.ToString("o"));
        if (issue)
        {
            if (!ModernDialog.Confirm(this, "Confira o seu e-mail",
                $"O e-mail {acc.Email} parece estar errado ({acc.EmailIssueLabel}). Sem um e-mail certo você não consegue recuperar a conta se esquecer a senha.", "Corrigir agora")) return;
            using var d = new SettingsDialog.EmailDialog(acc.Email);
            if (d.ShowModal(this) == DialogResult.OK) ModernDialog.ShowInfo(this, "E-mail", "Pronto! O e-mail foi salvo. Mandamos um link para você confirmar.");
            return;
        }
        if (!ModernDialog.Confirm(this, "Confirme o seu e-mail",
            $"Mandamos um link para {acc.Email} confirmar que o e-mail é seu (veja também o spam).\n\nNão chegou? Podemos mandar de novo.", "Mandar de novo")) return;
        try { ModernDialog.ShowInfo(this, "E-mail", await _api.ResendEmailConfirmation()); }
        catch (Exception ex) { ModernDialog.ShowError(this, "E-mail", ex.Message); }
    }
}
