#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════════════════════════
# VYRON v6.99 — copia o banco (PostgreSQL) de um lugar para outro: do banco próprio para a Supabase, ou de volta.
#
#   db-move.sh ORIGEM DESTINO [--wipe-dest] [--pgbin /usr/lib/postgresql/17/bin]
#
#   ORIGEM e DESTINO: endereços postgresql://usuario:senha@host:porta/banco (com ?sslmode=require para a Supabase)
#   --wipe-dest: APAGA as tabelas do destino antes de copiar (só para voltar ao banco próprio; nunca na Supabase)
#
# O que faz: confere as versões e o destino vazio → cópia do esquema "public" (só tabelas, dados, sequências, índices e
# chaves: nada de dono/permissões/extensões da origem) → restaura numa transação só (falhou = nada fica pela metade) →
# confere tabela por tabela que o número de linhas é o mesmo → se o destino é a Supabase, fecha as tabelas para a API dela.
# Nada é apagado na ORIGEM. O VYRON deve estar PARADO (cluster.sh supabase faz isso sozinho).
# ═══════════════════════════════════════════════════════════════════════════════════════════
set -euo pipefail
die()  { echo -e "\nERRO: $*" >&2; exit 1; }
say()  { echo -e "==> $*"; }

SRC="${1:-}"; DST="${2:-}"; shift 2 || true
WIPE=0; PGBIN=""
while [ $# -gt 0 ]; do
  case "$1" in
    --wipe-dest) WIPE=1;;
    --pgbin) PGBIN="$2"; shift;;
    *) die "opção desconhecida: $1";;
  esac
  shift
done
[[ "$SRC" =~ ^postgres(ql)?:// ]] || die "ORIGEM precisa ser um endereço postgresql://..."
[[ "$DST" =~ ^postgres(ql)?:// ]] || die "DESTINO precisa ser um endereço postgresql://..."
[[ "$DST" =~ :6543(/|$) ]] && die "o DESTINO está na porta 6543 (pooler em modo transação). Use o pooler em modo SESSÃO (porta 5432)."
if [ -n "$PGBIN" ]; then export PATH="$PGBIN:$PATH"; fi
for t in psql pg_dump pg_restore; do command -v "$t" >/dev/null || die "falta o $t (instale o postgresql-client)."; done

q() { psql "$1" -X -v ON_ERROR_STOP=1 -tAqc "$2"; }
major() { q "$1" "SHOW server_version_num" | awk '{print int($1/10000)}'; }

say "Conferindo a origem e o destino"
SM=$(major "$SRC") || die "não conectei na ORIGEM."
DM=$(major "$DST") || die "não conectei no DESTINO (confira o endereço, a senha e o sslmode=require)."
CM=$(pg_dump --version | grep -oE '[0-9]+' | head -1)
echo "    origem: PostgreSQL $SM • destino: PostgreSQL $DM • ferramentas: $CM"
[ "$CM" -ge "$SM" ] || die "o pg_dump ($CM) é mais velho que a origem ($SM): instale o postgresql-client-$SM ou mais novo."
[ "$DM" -ge "$SM" ] || die "o destino ($DM) é mais velho que a origem ($SM): crie o projeto com o PostgreSQL $SM ou mais novo."
[ "$CM" -le "$DM" ] || echo "    aviso: ferramentas ($CM) mais novas que o destino ($DM) — se a restauração reclamar, use --pgbin da versão $DM."

TABLES=$(q "$SRC" "SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY 1")
[ -n "$TABLES" ] || die "a ORIGEM não tem tabelas no esquema public."
grep -qx 'Users' <<<"$TABLES" || die "a ORIGEM não parece ser o banco do VYRON (não tem a tabela Users)."
EXIST=$(q "$DST" "SELECT count(*) FROM pg_tables WHERE schemaname = 'public'")
if [ "$EXIST" != "0" ]; then
  if [ "$WIPE" = 1 ]; then
    q "$DST" "SELECT 1 FROM pg_roles WHERE rolname = 'anon'" | grep -q 1 && die "--wipe-dest não é permitido num banco da Supabase."
    say "Apagando as $EXIST tabela(s) do DESTINO (--wipe-dest)"
    q "$DST" "DO \$w\$ DECLARE r record; BEGIN FOR r IN SELECT tablename FROM pg_tables WHERE schemaname = 'public' LOOP EXECUTE format('DROP TABLE IF EXISTS public.%I CASCADE', r.tablename); END LOOP; END \$w\$;" >/dev/null
  else
    die "o DESTINO já tem $EXIST tabela(s) no esquema public. Use um banco vazio (projeto novo na Supabase)."
  fi
fi

TMP=$(mktemp -d); trap 'rm -rf "$TMP"' EXIT; chmod 700 "$TMP"
say "Copiando a origem (pg_dump)"
pg_dump "$SRC" -Fc -Z 6 -n public --no-owner --no-acl --no-comments -f "$TMP/vyron.dump" 2>/dev/null \
  || pg_dump "$SRC" -Fc -Z 6 -n public --no-owner --no-acl -f "$TMP/vyron.dump"
echo "    $(du -h "$TMP/vyron.dump" | cut -f1)"
# só o que é do VYRON: tabelas, dados, sequências, valores padrão, índices e chaves (nada de esquema/extensão/comentário)
pg_restore -l "$TMP/vyron.dump" | grep -E '^[0-9]+; [0-9]+ [0-9]+ (TABLE|TABLE DATA|SEQUENCE|SEQUENCE SET|SEQUENCE OWNED BY|DEFAULT|INDEX|CONSTRAINT|FK CONSTRAINT) public ' > "$TMP/list" || true
# v7.40: índices que dependem de extensão (busca por trigramas) ficam de fora — o servidor cria de novo ao ligar, no esquema
# certo do destino (na Supabase as extensões ficam em "extensions", não em "public")
sed -i -E '/ INDEX public [^ ]*_trgm /d' "$TMP/list"
[ -s "$TMP/list" ] || die "a cópia veio vazia."
say "Restaurando no destino ($(grep -c ' TABLE DATA ' "$TMP/list") tabelas com dados; tudo ou nada)"
pg_restore --no-owner --no-acl --exit-on-error --single-transaction -L "$TMP/list" -d "$DST" "$TMP/vyron.dump" \
  || die "a restauração falhou — o destino ficou como estava (nada pela metade). A origem não foi tocada."

say "Conferindo linha por linha (contagem de cada tabela)"
bad=0; total=0
while read -r t; do
  [ -n "$t" ] || continue
  a=$(q "$SRC" "SELECT count(*) FROM public.\"$t\""); b=$(q "$DST" "SELECT count(*) FROM public.\"$t\"" 2>/dev/null || echo "faltando")
  total=$((total + a))
  if [ "$a" != "$b" ]; then echo "    DIFERENTE: $t origem=$a destino=$b"; bad=1; fi
done <<<"$TABLES"
[ "$bad" = 0 ] || die "a contagem não bateu (veja acima). Não troque o VYRON para o destino."
echo "    $(wc -l <<<"$TABLES") tabelas, $total linhas: tudo igual"

if q "$DST" "SELECT 1 FROM pg_roles WHERE rolname = 'anon'" | grep -q 1; then
  say "Supabase: fechando as tabelas para a API da Supabase (RLS ligado, sem direitos para anon/authenticated)"
  psql "$DST" -X -v ON_ERROR_STOP=1 -q <<'SQL'
DO $vy$
DECLARE r record; ro text;
BEGIN
  FOR r IN SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
           WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p') AND NOT c.relrowsecurity
             AND pg_has_role(c.relowner, 'USAGE') LOOP
    EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', r.relname);
  END LOOP;
  FOREACH ro IN ARRAY ARRAY['anon', 'authenticated'] LOOP
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = ro) THEN
      EXECUTE format('REVOKE ALL ON ALL TABLES IN SCHEMA public FROM %I', ro);
      EXECUTE format('REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM %I', ro);
      EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON TABLES FROM %I', ro);
      EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE ALL ON SEQUENCES FROM %I', ro);
      -- v7.41: também as funções e o direito de criar coisas no esquema public
      BEGIN EXECUTE format('REVOKE ALL ON ALL FUNCTIONS IN SCHEMA public FROM %I', ro); EXCEPTION WHEN OTHERS THEN NULL; END;
      BEGIN EXECUTE format('REVOKE CREATE ON SCHEMA public FROM %I', ro); EXCEPTION WHEN OTHERS THEN NULL; END;
    END IF;
  END LOOP;
  BEGIN EXECUTE format('GRANT USAGE, CREATE ON SCHEMA public TO %I', current_user); EXCEPTION WHEN OTHERS THEN NULL; END;
  BEGIN REVOKE CREATE ON SCHEMA public FROM PUBLIC; EXCEPTION WHEN OTHERS THEN NULL; END;
END $vy$;
SQL
  echo "    pronto (desligue também a Data API no painel da Supabase: Integrations › Data API)"
fi
say "Cópia concluída."
