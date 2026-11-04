namespace Vyron;

/// <summary>
/// v3.8 — Cartão de perfil ao clicar no nome (lista de membros, autor da mensagem, menção, quem está na voz),
/// com mensagem direta mesmo sem ser amigo e "Adicionar amigo", como no Discord.
/// </summary>
public sealed partial class ChatHomeForm
{
    void InitProfiles()
    {
        _members.MemberClicked += (m, p) => ShowProfile(m.UserId, p, leftOf: true);
        _sidebar.Channels.VoiceUserClicked += (u, _, p) => ShowProfile(u.UserId, p);
    }

    void ShowProfile(int userId, Point screen, bool leftOf = false)
    {
        var pop = ProfilePopup.Open(this, _api, SeedFor(userId), screen, leftOf);
        pop.MessageRequested += (uid, name) => OpenDmWith(uid, name);
        pop.QuickMessageRequested += QuickDm;
        pop.FriendsChanged += async () => { try { await _friendsPage.RefreshAsync(); } catch { } };
        pop.EditProfileRequested += async () => await OpenProfileSettings();
        pop.SteamRequested += OpenSteam;   // v7.15
        pop.ReportRequested += (uid, name) => OpenReport("profile", null, uid, name);   // v6.3
        pop.ConcernRequested += (uid, name) => _ = SupportUi.Concern(this, _api, uid, name);   // v6.3 passo 4
    }

    static string BaseRoleName(string? r) => (r ?? "").ToLowerInvariant() switch
    {
        "owner" => "Dono", "admin" => "Admin", "moderator" => "Moderador", _ => ""
    };

    /// <summary>O que já sabemos da pessoa (o cartão abre na hora e completa quando o servidor responde).</summary>
    ProfilePopup.Seed SeedFor(int userId)
    {
        var m = _members.Members.FirstOrDefault(x => x.UserId == userId);
        if (m != null && !_homeMode)
        {
            var roles = new List<(string, Color)>();
            var baseName = BaseRoleName(m.Role);
            if (baseName.Length > 0) roles.Add((baseName, ModernTheme.RoleColor(m.Role)));
            roles.AddRange(RolesOf(m).Select(r => (r.Name, ParseColor(r.Color) ?? ModernTheme.Muted)));
            return new ProfilePopup.Seed(m.UserId, m.Name, m.Username, string.IsNullOrWhiteSpace(m.AvatarUrl) ? null : m.AvatarUrl, m.Status, MemberColor(m), roles);
        }
        if (userId == ClientSession.UserId)
            return new ProfilePopup.Seed(userId, _myName, ClientSession.Username, string.IsNullOrWhiteSpace(_myAvatar) ? null : _myAvatar, _myStatus);
        if (_dm != null && _dm.OtherUserId == userId)
            return new ProfilePopup.Seed(userId, _dm.Name, _dm.Username, string.IsNullOrWhiteSpace(_dm.AvatarUrl) ? null : _dm.AvatarUrl, _dm.Status);
        if (_friendsPage.Friends.FirstOrDefault(x => x.Id == userId) is SocialUserItem f)
            return new ProfilePopup.Seed(userId, f.DisplayName, f.Username, string.IsNullOrWhiteSpace(f.AvatarUrl) ? null : f.AvatarUrl, f.Status);
        if (m != null)
            return new ProfilePopup.Seed(m.UserId, m.Name, m.Username, string.IsNullOrWhiteSpace(m.AvatarUrl) ? null : m.AvatarUrl, m.Status);
        var v = FindVoiceUser(userId);
        return new ProfilePopup.Seed(userId, v?.Name ?? "Usuário", "", v?.AvatarUrl);
    }

    /// <summary>Mensagem escrita no cartão: abre (ou cria) a DM, envia e mostra a conversa.</summary>
    async Task QuickDm(int userId, string name, string text)
    {
        try
        {
            var conv = await _api.OpenDm(userId);
            await _api.SendDm(conv.Id, text, DetectType(text));
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem direta", ex.Message); return; }
        await OpenDmWith(userId, name);
    }
}
