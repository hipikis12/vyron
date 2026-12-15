using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Dtos;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v3.4 — Configurações do servidor: nome, categorias, ordem dos canais (arrastar), renomear canal
/// e cargos personalizados com cor, "exibir separado" e permissões.
/// </summary>
[Authorize, ApiController, Route("api/servers/{serverId:int}")]
public sealed class ServerController(AppDbContext db, ServerPermissionService perms, ServerEvents events, AuditLog audit, Membership membership, IConfiguration cfg) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$");

    // ── servidor ───────────────────────────────────────────────
    [HttpPatch("")]
    public async Task<IActionResult> Update(int serverId, UpdateServerRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        var name = (r.Name ?? "").Trim();
        if (name.Length == 0) return BadRequest("O nome do servidor não pode ficar vazio.");
        if (await this.Filter().NameProblem(name) is string np) return BadRequest(np);   // v6.3
        s.Name = name.Length > 100 ? name[..100] : name;
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Renomeou o servidor", null, s.Name);
        await events.ServerUpdated(serverId);
        return Ok(new { s.Id, s.Name, s.IconUrl });
    }

    /// <summary>v5.2: sala "Ausente" (AFK) e tempo silenciado até mover (0 = nunca move sozinho).</summary>
    [HttpPut("afk")]
    public async Task<IActionResult> SetAfk(int serverId, AfkSettingsRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        if (r.ChannelId is int cid && !await db.Channels.AnyAsync(c => c.Id == cid && c.ServerId == serverId && c.Type == "Voice"))
            return BadRequest("Escolha uma sala de voz deste servidor.");
        var allowed = new[] { 0, 1, 5, 10, 15, 30, 60 };
        s.AfkChannelId = r.ChannelId;
        s.AfkTimeoutMinutes = allowed.Contains(r.TimeoutMinutes) ? r.TimeoutMinutes : 10;
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Mudou a sala Ausente", null, s.AfkChannelId == null ? "nenhuma" : $"{s.AfkTimeoutMinutes} min");
        await events.ServerUpdated(serverId);
        return Ok(new { s.AfkChannelId, s.AfkTimeoutMinutes });
    }

    // ── v6.22: aviso de sala de voz e prazo dos arquivos ────────────────
    public sealed record AlertSettingsRequest(bool Enabled, List<int>? ChannelIds);
    public sealed record AlertModeRequest(string? Mode);
    public sealed record FileSettingsRequest(int RetentionDays, bool? BlockExecutables = null);
    public static readonly int[] RetentionChoices = [0, 1, 3, 7, 15, 30, 60, 90, 180, 365];

    /// <summary>O que o dono ligou (aviso de sala, salas, prazo dos arquivos) e como você quer o aviso neste servidor.</summary>
    [HttpGet("alerts")]
    public async Task<IActionResult> GetAlerts(int serverId)
    {
        if (!await db.ServerMembers.AnyAsync(m => m.ServerId == serverId && m.UserId == Uid)) return Forbid();
        var s = await db.Servers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        var mode = await db.VoiceAlertPrefs.AsNoTracking().Where(p => p.ServerId == serverId && p.UserId == Uid).Select(p => p.Mode).FirstOrDefaultAsync() ?? "open";
        return Ok(new { enabled = s.VoiceAlerts, channelIds = VoiceAlerts.ParseChannels(s.VoiceAlertChannels).ToList(), mode, retentionDays = s.FileRetentionDays, retentionChoices = RetentionChoices, blockExecutables = s.BlockExecutables });
    }

    [HttpPut("alerts")]
    public async Task<IActionResult> SetAlerts(int serverId, AlertSettingsRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        var ids = (r.ChannelIds ?? new()).Distinct().ToList();
        if (ids.Count > 0) ids = await db.Channels.Where(c => c.ServerId == serverId && c.Type == "Voice" && ids.Contains(c.Id)).Select(c => c.Id).ToListAsync();
        s.VoiceAlerts = r.Enabled; s.VoiceAlertChannels = string.Join(",", ids.OrderBy(x => x));
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, r.Enabled ? "Ligou o aviso de sala de voz" : "Desligou o aviso de sala de voz", null, ids.Count == 0 ? "todas as salas" : $"{ids.Count} sala(s)");
        await events.ServerUpdated(serverId);
        return Ok(new { enabled = s.VoiceAlerts, channelIds = ids });
    }

    /// <summary>Como VOCÊ quer o aviso neste servidor: open (a sala abriu), all (toda entrada), friends (só amigos), off.</summary>
    [HttpPut("alerts/me")]
    public async Task<IActionResult> SetMyAlert(int serverId, AlertModeRequest r)
    {
        if (!await db.ServerMembers.AnyAsync(m => m.ServerId == serverId && m.UserId == Uid)) return Forbid();
        var mode = VoiceAlerts.Modes.Contains(r.Mode ?? "") ? r.Mode! : "open";
        var p = await db.VoiceAlertPrefs.FirstOrDefaultAsync(x => x.ServerId == serverId && x.UserId == Uid);
        if (p == null) db.VoiceAlertPrefs.Add(new VoiceAlertPref { ServerId = serverId, UserId = Uid, Mode = mode }); else p.Mode = mode;
        await db.SaveChangesAsync();
        return Ok(new { mode });
    }

    /// <summary>Prazo dos arquivos do servidor: arquivos mais velhos que isso são apagados (0 = nunca).</summary>
    [HttpPut("files")]
    public async Task<IActionResult> SetFiles(int serverId, FileSettingsRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        if (!RetentionChoices.Contains(r.RetentionDays)) return BadRequest("Prazo inválido.");
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        bool daysChanged = s.FileRetentionDays != r.RetentionDays;
        bool execChanged = r.BlockExecutables is bool be && be != s.BlockExecutables;
        s.FileRetentionDays = r.RetentionDays;
        if (r.BlockExecutables is bool b) s.BlockExecutables = b;
        await db.SaveChangesAsync();
        FileRules.Forget(serverId);
        if (daysChanged || !execChanged) await audit.Add(serverId, Uid, "Mudou o prazo dos arquivos", null, r.RetentionDays == 0 ? "nunca apagar" : $"{r.RetentionDays} dia(s)");
        if (execChanged) await audit.Add(serverId, Uid, s.BlockExecutables ? "Bloqueou o envio de arquivos executáveis" : "Liberou o envio de arquivos executáveis (com aviso)", null, "canais do servidor");   // v7.25
        await events.ServerUpdated(serverId);
        return Ok(new { retentionDays = s.FileRetentionDays, blockExecutables = s.BlockExecutables });
    }

    [HttpDelete("")]
    public async Task<IActionResult> DeleteServer(int serverId)
    {
        var role = await perms.Role(serverId, Uid);
        if (!ServerPermissionService.AtLeast(role, "Owner")) return StatusCode(403, "Só o dono pode excluir o servidor.");
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        await membership.DeleteServer(s, "o dono (o servidor foi excluído)");   // v5.8: mesma rotina do painel de administração
        return NoContent();
    }

    [HttpPost("leave")]
    public async Task<IActionResult> Leave(int serverId)
    {
        var m = await db.ServerMembers.FirstOrDefaultAsync(x => x.ServerId == serverId && x.UserId == Uid); if (m == null) return NotFound();
        if (m.Role == "Owner") return BadRequest("O dono não pode sair do próprio servidor. Exclua o servidor ou transfira antes.");
        db.ServerMembers.Remove(m);
        db.MemberRoles.RemoveRange(db.MemberRoles.Where(x => x.ServerId == serverId && x.UserId == Uid));
        await db.ChannelAccesses.Where(a => a.UserId == Uid && db.Channels.Any(c => c.Id == a.ChannelId && c.ServerId == serverId)).ExecuteDeleteAsync();   // v5.6.1
        PermCache.Bump();   // v6.18: voltar por convite não devolve canais privados
        await db.SaveChangesAsync();
        await membership.Detach(serverId, Uid);   // v5.6.1: para de receber as mensagens do servidor e sai da voz
        PublicServer.MarkLeft(serverId, Uid);   // v7.30: quem sai do servidor geral não volta sozinho
        await events.RolesChanged(serverId);
        return NoContent();
    }

    // ── categorias e ordem ─────────────────────────────────────
    [HttpGet("categories")]
    public async Task<IActionResult> Categories(int serverId)
    {
        if (await perms.Role(serverId, Uid) == null) return Forbid();
        return Ok(await db.ChannelCategories.AsNoTracking().Where(c => c.ServerId == serverId).OrderBy(c => c.Position).ThenBy(c => c.Id).ToListAsync());
    }

    [HttpPost("categories")]
    public async Task<IActionResult> CreateCategory(int serverId, CategoryRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageChannels)) return Forbid();
        var name = (r.Name ?? "").Trim(); if (name.Length == 0) return BadRequest("Dê um nome à categoria.");
        var pos = (await db.ChannelCategories.Where(c => c.ServerId == serverId).MaxAsync(c => (int?)c.Position) ?? -1) + 1;
        var c = new ChannelCategory { ServerId = serverId, Name = name.Length > 100 ? name[..100] : name, Position = pos };
        db.ChannelCategories.Add(c); await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Criou categoria", null, c.Name);
        await events.ChannelsChanged(serverId);
        return Ok(c);
    }

    [HttpPatch("categories/{categoryId:int}")]
    public async Task<IActionResult> RenameCategory(int serverId, int categoryId, CategoryRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageChannels)) return Forbid();
        var c = await db.ChannelCategories.FirstOrDefaultAsync(x => x.Id == categoryId && x.ServerId == serverId); if (c == null) return NotFound();
        var name = (r.Name ?? "").Trim(); if (name.Length == 0) return BadRequest("Dê um nome à categoria.");
        c.Name = name.Length > 100 ? name[..100] : name; await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Renomeou categoria", null, c.Name);
        await events.ChannelsChanged(serverId);
        return Ok(c);
    }

    /// <summary>Exclui a categoria; os canais dela ficam sem categoria (no topo da lista), como no Discord.</summary>
    [HttpDelete("categories/{categoryId:int}")]
    public async Task<IActionResult> DeleteCategory(int serverId, int categoryId)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageChannels)) return Forbid();
        var c = await db.ChannelCategories.FirstOrDefaultAsync(x => x.Id == categoryId && x.ServerId == serverId); if (c == null) return NotFound();
        var start = (await db.Channels.Where(x => x.ServerId == serverId && x.CategoryId == null).MaxAsync(x => (int?)x.Position) ?? -1) + 1;
        foreach (var ch in await db.Channels.Where(x => x.CategoryId == categoryId).OrderBy(x => x.Position).ToListAsync()) { ch.CategoryId = null; ch.Position = start++; }
        db.ChannelCategories.Remove(c); await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Excluiu categoria", null, c.Name);
        await events.ChannelsChanged(serverId);
        return NoContent();
    }

    /// <summary>Salva a ordem depois de arrastar: posição das categorias e categoria/posição de cada canal.</summary>
    [HttpPut("layout")]
    public async Task<IActionResult> Layout(int serverId, LayoutRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageChannels)) return Forbid();
        var cats = await db.ChannelCategories.Where(c => c.ServerId == serverId).ToDictionaryAsync(c => c.Id);
        var chans = await db.Channels.Where(c => c.ServerId == serverId).ToDictionaryAsync(c => c.Id);
        foreach (var it in r.Categories ?? new()) if (cats.TryGetValue(it.Id, out var c)) c.Position = it.Position;
        foreach (var it in r.Channels ?? new())
        {
            if (!chans.TryGetValue(it.Id, out var ch)) continue;
            ch.CategoryId = it.CategoryId is int cid && cats.ContainsKey(cid) ? cid : null;
            ch.Position = it.Position;
        }
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Reordenou canais");
        await events.ChannelsChanged(serverId);
        return Ok();
    }

    [HttpPatch("channels/{channelId:int}")]
    public async Task<IActionResult> RenameChannel(int serverId, int channelId, UpdateChannelRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageChannels)) return Forbid();
        var c = await db.Channels.FirstOrDefaultAsync(x => x.Id == channelId && x.ServerId == serverId); if (c == null) return NotFound();
        var name = (r.Name ?? "").Trim(); if (name.Length == 0) return BadRequest("Dê um nome ao canal.");
        if (await this.Filter().NameProblem(name, serverId) is string np) return BadRequest(np);   // v6.3
        if (c.Type == "Text") name = Regex.Replace(name.ToLowerInvariant(), "\\s+", "-");   // canais de texto do Discord: minúsculas e hífens
        c.Name = name.Length > 100 ? name[..100] : name; await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Renomeou canal", null, c.Name);
        await events.ChannelsChanged(serverId);
        return Ok(c);
    }

    // ── cargos personalizados ──────────────────────────────────
    [HttpGet("roles")]
    public async Task<IActionResult> Roles(int serverId)
    {
        if (await perms.Role(serverId, Uid) == null) return Forbid();
        var counts = await db.MemberRoles.AsNoTracking().Where(m => m.ServerId == serverId).GroupBy(m => m.RoleId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var roles = await db.ServerRoles.AsNoTracking().Where(r => r.ServerId == serverId).OrderByDescending(r => r.Position).ToListAsync();
        return Ok(roles.Select(r => new { r.Id, r.ServerId, r.Name, r.Color, r.Position, r.Hoist, r.Permissions, Members = counts.GetValueOrDefault(r.Id) }));
    }

    /// <summary>Quem tem "Gerenciar cargos" mexe só em cargos abaixo do seu mais alto (Admin/Dono mexem em todos)
    /// e não pode dar permissões que não tem.</summary>
    async Task<(ServerPermissionService.Power Me, IActionResult? Error)> RoleEditor(int serverId)
    {
        var me = await perms.PowerOf(serverId, Uid);
        if ((me.Permissions & Perm.ManageRoles) == 0) return (me, Forbid());
        return (me, null);
    }

    static bool CanTouch(ServerPermissionService.Power me, ServerRole role) => me.BaseRank >= 3 || role.Position < me.TopPosition;

    static string CleanColor(string? c) => c != null && HexColor.IsMatch(c.Trim()) ? c.Trim().ToUpperInvariant() : "";

    [HttpPost("roles")]
    public async Task<IActionResult> CreateRole(int serverId, RoleRequest r)
    {
        var (me, err) = await RoleEditor(serverId); if (err != null) return err;
        if (await db.ServerRoles.CountAsync(x => x.ServerId == serverId) >= 100) return BadRequest("Limite de 100 cargos por servidor.");
        var granted = (Perm)r.Permissions & Perm.All;
        if ((granted & ~me.Permissions) != 0) return StatusCode(403, "Você não pode dar permissões que você não tem.");
        // cargo novo entra embaixo de todos (como no Discord)
        foreach (var x in await db.ServerRoles.Where(x => x.ServerId == serverId).ToListAsync()) x.Position++;
        var name = (r.Name ?? "").Trim(); if (name.Length == 0) name = "novo cargo";
        var role = new ServerRole { ServerId = serverId, Name = name.Length > 100 ? name[..100] : name, Color = CleanColor(r.Color), Hoist = r.Hoist, Permissions = (long)granted, Position = 0 };
        db.ServerRoles.Add(role); await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Criou cargo", null, role.Name);
        await events.RolesChanged(serverId);
        return Ok(role);
    }

    [HttpPatch("roles/{roleId:int}")]
    public async Task<IActionResult> UpdateRole(int serverId, int roleId, RoleRequest r)
    {
        var (me, err) = await RoleEditor(serverId); if (err != null) return err;
        var role = await db.ServerRoles.FirstOrDefaultAsync(x => x.Id == roleId && x.ServerId == serverId); if (role == null) return NotFound();
        if (!CanTouch(me, role)) return StatusCode(403, "Você só pode editar cargos abaixo do seu cargo mais alto.");
        var granted = (Perm)r.Permissions & Perm.All;
        var added = granted & ~(Perm)role.Permissions;
        if ((added & ~me.Permissions) != 0) return StatusCode(403, "Você não pode dar permissões que você não tem.");
        var name = (r.Name ?? "").Trim(); if (name.Length == 0) return BadRequest("O cargo precisa de um nome.");
        role.Name = name.Length > 100 ? name[..100] : name; role.Color = CleanColor(r.Color); role.Hoist = r.Hoist; role.Permissions = (long)granted;
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Editou cargo", null, role.Name);
        await events.RolesChanged(serverId);
        return Ok(role);
    }

    [HttpDelete("roles/{roleId:int}")]
    public async Task<IActionResult> DeleteRole(int serverId, int roleId)
    {
        var (me, err) = await RoleEditor(serverId); if (err != null) return err;
        var role = await db.ServerRoles.FirstOrDefaultAsync(x => x.Id == roleId && x.ServerId == serverId); if (role == null) return NotFound();
        if (!CanTouch(me, role)) return StatusCode(403, "Você só pode excluir cargos abaixo do seu cargo mais alto.");
        db.MemberRoles.RemoveRange(db.MemberRoles.Where(m => m.RoleId == roleId));
        db.ServerRoles.Remove(role); await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Excluiu cargo", null, role.Name);
        await events.RolesChanged(serverId);
        return NoContent();
    }

    /// <summary>Nova ordem (do mais alto para o mais baixo). Só Admin/Dono.</summary>
    [HttpPut("roles/order")]
    public async Task<IActionResult> OrderRoles(int serverId, RoleOrderRequest r)
    {
        if (!ServerPermissionService.AtLeast(await perms.Role(serverId, Uid), "Admin")) return StatusCode(403, "Só Admin ou Dono reordenam cargos.");
        var roles = await db.ServerRoles.Where(x => x.ServerId == serverId).ToDictionaryAsync(x => x.Id);
        var ids = (r.RoleIds ?? new()).Where(roles.ContainsKey).Distinct().ToList();
        ids.AddRange(roles.Values.OrderByDescending(x => x.Position).Select(x => x.Id).Where(id => !ids.Contains(id)));
        for (int i = 0; i < ids.Count; i++) roles[ids[i]].Position = ids.Count - 1 - i;
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Reordenou cargos");
        await events.RolesChanged(serverId);
        return Ok();
    }

    /// <summary>Define os cargos personalizados de um membro.</summary>
    [HttpPut("members/{userId:int}/roles")]
    public async Task<IActionResult> SetMemberRoles(int serverId, int userId, MemberRolesRequest r)
    {
        var (me, err) = await RoleEditor(serverId); if (err != null) return err;
        if (!await db.ServerMembers.AnyAsync(x => x.ServerId == serverId && x.UserId == userId)) return NotFound();
        if (userId != Uid && !ServerPermissionService.Outranks(me, await perms.PowerOf(serverId, userId)) && me.BaseRank < 3)
            return StatusCode(403, "Você só pode mudar os cargos de quem está abaixo de você.");
        var roles = await db.ServerRoles.Where(x => x.ServerId == serverId).ToDictionaryAsync(x => x.Id);
        var wanted = (r.RoleIds ?? new()).Where(roles.ContainsKey).ToHashSet();
        var current = await db.MemberRoles.Where(m => m.ServerId == serverId && m.UserId == userId).ToListAsync();
        var changed = current.Select(c => c.RoleId).ToHashSet();
        changed.SymmetricExceptWith(wanted);
        if (changed.Any(id => roles.TryGetValue(id, out var rr) && !CanTouch(me, rr))) return StatusCode(403, "Você só pode dar ou tirar cargos abaixo do seu cargo mais alto.");
        db.MemberRoles.RemoveRange(current.Where(c => !wanted.Contains(c.RoleId)));
        foreach (var id in wanted.Where(id => current.All(c => c.RoleId != id)))
            db.MemberRoles.Add(new MemberRole { ServerId = serverId, UserId = userId, RoleId = id });
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Mudou cargos do membro", userId, string.Join(", ", wanted.Select(id => roles[id].Name)));
        await events.RolesChanged(serverId);
        return Ok();
    }
}
