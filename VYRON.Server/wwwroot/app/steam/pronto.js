// VYRON (v7.15) — volta do "Entrar com a Steam": mostra se deu certo (o servidor já conferiu tudo com a Steam)
"use strict";
(function () {
  const r = (/[?&]r=([a-z-]{1,20})/.exec(location.search) || [])[1] || "";
  const M = {
    ok: ["✅", "Steam conectada!", "Seus jogos, horas e conquistas já aparecem no seu perfil do VYRON. Escolha o que mostrar em Configurações › 🎮 Steam."],
    privado: ["⚠️", "Steam conectada — mas o perfil está privado", "Para mostrar jogos e horas, na Steam: Perfil › Editar perfil › Privacidade › “Detalhes de jogos” = Público. Depois toque em Atualizar no VYRON."],
    cancelou: ["↩️", "Você cancelou", "Nada foi conectado. Pode tentar de novo quando quiser."],
    expirou: ["⌛", "O pedido expirou", "Passou muito tempo (ou o link já foi usado). Volte ao VYRON e toque em “Entrar com a Steam” de novo."],
    invalido: ["⛔", "Não deu para confirmar com a Steam", "A resposta da Steam não pôde ser conferida. Tente de novo."],
    "em-uso": ["🔒", "Essa conta da Steam já está ligada", "Essa conta da Steam já está conectada a outra conta do VYRON. Desconecte lá antes."],
    off: ["⏸️", "Integração desligada", "A integração com a Steam está desligada no momento."]
  };
  const m = M[r] || M.invalido;
  document.getElementById("ico").textContent = m[0];
  document.getElementById("tt").textContent = m[1];
  document.getElementById("tx").textContent = m[2];
  document.title = m[1] + " — VYRON";
})();
