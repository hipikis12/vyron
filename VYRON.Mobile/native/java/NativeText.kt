package br.com.vyronbr.app

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.LinkAnnotation
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.TextLinkStyles
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.withLink
import androidx.compose.ui.text.withStyle

/**
 * VYRON v7.59 — o texto das mensagens nas telas nativas: **negrito**, *itálico*, __sublinhado__, ~~riscado~~, `código`,
 * blocos ```código```, > citação, ||spoiler||, links e @menções (as mesmas marcações da página, em versão leve).
 */
object NText {
    val link = Color(0xFF5EEAD4)
    private val codeBg = Color(0xFF061226)
    private val mention = Color(0xFF99F6EC)
    private val mentionBg = Color(0x2622E4D6)
    private val URL = Regex("""https?://[^\s<>]+[^\s<>.,:;"')\]!?]""")

    fun format(text: String, me: String): AnnotatedString = buildAnnotatedString {
        var rest = text
        // blocos de código primeiro (dentro deles nada é formatado)
        val block = Regex("```(?:[a-zA-Z0-9+#-]*\\n)?([\\s\\S]*?)```")
        var pos = 0
        for (m in block.findAll(rest)) {
            inline(this, rest.substring(pos, m.range.first), me)
            withStyle(SpanStyle(fontFamily = FontFamily.Monospace, background = codeBg)) { append(m.groupValues[1].trimEnd('\n')) }
            pos = m.range.last + 1
        }
        inline(this, rest.substring(pos), me)
    }

    private fun inline(b: AnnotatedString.Builder, text: String, me: String) {
        val lines = text.split('\n')
        lines.forEachIndexed { li, line0 ->
            var line = line0
            if (line.startsWith("> ")) { b.withStyle(SpanStyle(color = Color(0xFF8FA6C4))) { b.append("▎ ") }; line = line.substring(2) }
            spans(b, line, me)
            if (li < lines.size - 1) b.append('\n')
        }
    }

    // marcação → estilo (a ordem importa: ** antes de *, __ antes de _)
    private val marks = listOf(
        "`" to SpanStyle(fontFamily = FontFamily.Monospace, background = codeBg),
        "**" to SpanStyle(fontWeight = FontWeight.Bold),
        "__" to SpanStyle(textDecoration = TextDecoration.Underline),
        "~~" to SpanStyle(textDecoration = TextDecoration.LineThrough),
        "||" to SpanStyle(background = Color(0xFF1B3358), color = Color(0xFF1B3358)),
        "*" to SpanStyle(fontStyle = FontStyle.Italic),
        "_" to SpanStyle(fontStyle = FontStyle.Italic)
    )

    private fun spans(b: AnnotatedString.Builder, s: String, me: String) {
        var i = 0
        val plain = StringBuilder()
        fun flush() { if (plain.isNotEmpty()) { words(b, plain.toString(), me); plain.clear() } }
        while (i < s.length) {
            var matched = false
            for ((mk, st) in marks) {
                if (!s.startsWith(mk, i)) continue
                if ((mk == "_" || mk == "*") && i > 0 && s[i - 1].isLetterOrDigit()) continue   // snake_case e 2*3 não viram itálico
                val end = s.indexOf(mk, i + mk.length)
                if (end <= i + mk.length) continue
                val inner = s.substring(i + mk.length, end)
                if (inner.isBlank() || inner.startsWith(" ")) continue
                flush()
                b.withStyle(st) { if (mk == "`") b.append(inner) else spans(b, inner, me) }
                i = end + mk.length; matched = true; break
            }
            if (!matched) { plain.append(s[i]); i++ }
        }
        flush()
    }

    /** links e @menções no texto sem marcação */
    private fun words(b: AnnotatedString.Builder, s: String, me: String) {
        var pos = 0
        for (m in URL.findAll(s)) {
            mentions(b, s.substring(pos, m.range.first), me)
            b.withLink(LinkAnnotation.Url(m.value, TextLinkStyles(SpanStyle(color = link, textDecoration = TextDecoration.Underline)))) { b.append(m.value) }
            pos = m.range.last + 1
        }
        mentions(b, s.substring(pos), me)
    }

    private val MENTION = Regex("""(^|[\s(])@([\p{L}\p{N}_.]{2,32}|everyone|here)""")
    private fun mentions(b: AnnotatedString.Builder, s: String, me: String) {
        var pos = 0
        for (m in MENTION.findAll(s)) {
            val at = m.groups[2]!!.range.first - 1
            b.append(s.substring(pos, at))
            val mine = m.groupValues[2].equals(me, true) || m.groupValues[2] == "everyone" || m.groupValues[2] == "here"
            b.withStyle(SpanStyle(color = mention, background = if (mine) Color(0x55FFC857) else mentionBg, fontWeight = FontWeight.SemiBold)) { b.append("@" + m.groupValues[2]) }
            pos = m.range.last + 1
        }
        b.append(s.substring(pos))
    }

    fun size(n: Long): String {
        val u = arrayOf("B", "KB", "MB", "GB"); var v = n.toDouble(); var i = 0
        while (v >= 1024 && i < u.size - 1) { v /= 1024; i++ }
        return (if (i == 0) v.toLong().toString() else String.format(java.util.Locale("pt", "BR"), "%.1f", v)) + " " + u[i]
    }

    fun initials(n: String): String {
        val p = n.trim().split(Regex("\\s+")).filter { it.isNotEmpty() }
        return when { p.isEmpty() -> "?"; p.size == 1 -> p[0].take(1).uppercase(); else -> (p[0].take(1) + p[1].take(1)).uppercase() }
    }

    private val COLORS = longArrayOf(0xFF22E4D6, 0xFF7C5CF6, 0xFF3DFFA2, 0xFFFFC857, 0xFFFF5A5F, 0xFF5E9BFF)
    fun color(id: Int) = Color(COLORS[((id % 6) + 6) % 6])
}
