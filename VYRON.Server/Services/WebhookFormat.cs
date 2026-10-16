using System.Text;
using System.Text.Json;

namespace Vyron.Server.Services;

/// <summary>
/// v5.7 — Entende o corpo que outros sistemas mandam para a URL do webhook e transforma em texto do chat.
/// Aceita: formato do Discord ({"content","username","embeds"}), do Slack ({"text"}), eventos do GitHub
/// (cabeçalho X-GitHub-Event), JSON genérico ({"message"} / {"text"} / {"title","body"}) e texto puro.
/// </summary>
public static class WebhookFormat
{
    public static (string Content, string? Username) Parse(string body, string? contentType, string? githubEvent)
    {
        body ??= "";
        var trimmed = body.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('['))
            return (body.Trim(), null);   // texto puro (curl -d "deploy terminou")

        JsonDocument doc;
        try { doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 }); }
        catch (JsonException) { return (body.Trim(), null); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return ("", null);
            if (!string.IsNullOrWhiteSpace(githubEvent)) return (GitHub(githubEvent.Trim().ToLowerInvariant(), root), "GitHub");

            var username = Str(root, "username") ?? Str(root, "user_name") ?? Str(root, "name");
            var sb = new StringBuilder();
            var content = Str(root, "content") ?? Str(root, "text") ?? Str(root, "message") ?? Str(root, "msg");
            if (content == null && Str(root, "title") is string t)
                content = Str(root, "body") is string b ? $"**{t}**\n{b}" : $"**{t}**";
            if (!string.IsNullOrWhiteSpace(content)) sb.Append(content.Trim());

            // embeds do Discord: título, descrição, campos e link
            if (root.TryGetProperty("embeds", out var embeds) && embeds.ValueKind == JsonValueKind.Array)
                foreach (var e in embeds.EnumerateArray().Take(5))
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    var part = new StringBuilder();
                    if (Str(e, "title") is string et) part.Append("**").Append(et.Trim()).Append("**");
                    if (Str(e, "url") is string eu && IsHttp(eu)) part.Append(part.Length > 0 ? " — " : "").Append(eu);
                    if (Str(e, "description") is string ed) part.Append(part.Length > 0 ? "\n" : "").Append(ed.Trim());
                    if (e.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
                        foreach (var f in fields.EnumerateArray().Take(10))
                            if (Str(f, "name") is string fn && Str(f, "value") is string fv) part.Append("\n**").Append(fn.Trim()).Append(":** ").Append(fv.Trim());
                    if (e.TryGetProperty("footer", out var foot) && Str(foot, "text") is string ft) part.Append("\n_").Append(ft.Trim()).Append('_');
                    if (part.Length > 0) sb.Append(sb.Length > 0 ? "\n\n" : "").Append(part);
                }
            // attachments do Slack (texto antigo)
            if (sb.Length == 0 && root.TryGetProperty("attachments", out var att) && att.ValueKind == JsonValueKind.Array)
                foreach (var a in att.EnumerateArray().Take(5))
                    if ((Str(a, "text") ?? Str(a, "fallback")) is string at) sb.Append(sb.Length > 0 ? "\n" : "").Append(at.Trim());
            return (sb.ToString(), username);
        }
    }

    static string GitHub(string ev, JsonElement r)
    {
        var repo = Str(r, "repository", "full_name") ?? "repositório";
        var who = Str(r, "sender", "login") ?? "alguém";
        string action = Str(r, "action") ?? "";
        switch (ev)
        {
            case "ping": return $"🔗 Webhook do GitHub conectado a **{repo}**.";
            case "push":
            {
                var branch = (Str(r, "ref") ?? "").Replace("refs/heads/", "").Replace("refs/tags/", "tag ");
                var sb = new StringBuilder();
                int n = r.TryGetProperty("commits", out var commits) && commits.ValueKind == JsonValueKind.Array ? commits.GetArrayLength() : 0;
                sb.Append($"📦 **{who}** enviou {n} commit(s) para `{branch}` em **{repo}**");
                if (Str(r, "compare") is string cmp && IsHttp(cmp)) sb.Append($"\n{cmp}");
                if (n > 0)
                    foreach (var c in commits.EnumerateArray().Take(5))
                    {
                        var id = Str(c, "id") ?? ""; var msg = (Str(c, "message") ?? "").Split('\n')[0];
                        if (msg.Length > 100) msg = msg[..100] + "…";
                        sb.Append($"\n• `{(id.Length > 7 ? id[..7] : id)}` {msg}");
                    }
                if (n > 5) sb.Append($"\n… e mais {n - 5}");
                return sb.ToString();
            }
            case "pull_request":
            {
                var t = Str(r, "pull_request", "title") ?? ""; var num = Num(r, "number"); var url = Str(r, "pull_request", "html_url");
                if (action == "closed" && r.TryGetProperty("pull_request", out var pr) && pr.TryGetProperty("merged", out var mg) && mg.ValueKind == JsonValueKind.True) action = "merged";
                return $"🔀 **{who}** {Act(action)} o pull request #{num} em **{repo}**: {t}" + Link(url);
            }
            case "issues":
            {
                var t = Str(r, "issue", "title") ?? ""; var num = Str(r, "issue", "number") ?? Num(r, "issue", "number");
                return $"📝 **{who}** {Act(action)} a issue #{num} em **{repo}**: {t}" + Link(Str(r, "issue", "html_url"));
            }
            case "issue_comment":
            {
                var t = Str(r, "issue", "title") ?? ""; var num = Num(r, "issue", "number");
                var body = Str(r, "comment", "body") ?? ""; if (body.Length > 300) body = body[..300] + "…";
                return $"💬 **{who}** comentou em #{num} ({t}) em **{repo}**:\n> {body.Replace("\n", "\n> ")}" + Link(Str(r, "comment", "html_url"));
            }
            case "release":
            {
                var name = Str(r, "release", "name") ?? Str(r, "release", "tag_name") ?? "";
                return $"🚀 **{who}** {Act(action)} a versão **{name}** de **{repo}**" + Link(Str(r, "release", "html_url"));
            }
            case "workflow_run":
            {
                var name = Str(r, "workflow_run", "name") ?? "workflow"; var concl = Str(r, "workflow_run", "conclusion");
                var status = Str(r, "workflow_run", "status") ?? action;
                var icon = concl switch { "success" => "✅", "failure" => "❌", "cancelled" => "⏹️", _ => "⚙️" };
                return $"{icon} Workflow **{name}** em **{repo}**: {concl ?? status}" + Link(Str(r, "workflow_run", "html_url"));
            }
            case "star": return action == "deleted" ? $"**{who}** tirou a estrela de **{repo}**." : $"⭐ **{who}** deu estrela em **{repo}**.";
            default: return $"GitHub: evento `{ev}`{(action.Length > 0 ? $" ({action})" : "")} em **{repo}** por **{who}**.";
        }
    }

    static string Act(string a) => a switch
    {
        "opened" => "abriu", "closed" => "fechou", "reopened" => "reabriu", "merged" => "juntou (merge)", "edited" => "editou",
        "published" => "publicou", "created" => "criou", "released" => "lançou", "deleted" => "excluiu", "assigned" => "atribuiu",
        "labeled" => "marcou", "ready_for_review" => "marcou como pronto", "synchronize" => "atualizou", _ => a.Length > 0 ? a : "atualizou"
    };

    static string Link(string? url) => url != null && IsHttp(url) ? "\n" + url : "";
    static bool IsHttp(string u) => u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    static string? Str(JsonElement e, params string[] path)
    {
        foreach (var p in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return null;
        }
        return e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.GetRawText(),
            _ => null
        };
    }

    static string Num(JsonElement e, params string[] path) => Str(e, path) ?? "?";
}
