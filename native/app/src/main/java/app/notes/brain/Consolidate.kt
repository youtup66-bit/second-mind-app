package app.notes.brain

import app.notes.ai.Arabic

/**
 * منطق التوحيد الدوري للعقل (بلا اعتماد على أندرويد، فيُختبر آلياً):
 * كشف المكرر، ومرشحي التعارض، والأسئلة المعلّقة، والمهام المتأخرة.
 * لا يحذف شيئاً: ينتج «تنبيهات» يراها المستخدم والذكاء.
 */
enum class InsightKind(val id: String, val label: String) {
    DUPLICATE("duplicate", "مكرر"),
    CONFLICT("conflict", "تعارض"),
    QUESTION("question", "سؤال معلّق"),
    OVERDUE("overdue", "مهمة متأخرة");

    companion object {
        fun of(s: String) = values().firstOrNull { it.id == s } ?: QUESTION
    }
}

/** تنبيه من المراجعة. [ref] مفاتيح العناصر المعنية مثل "note:3,note:9". */
data class Insight(val id: Long, val kind: InsightKind, val text: String, val ref: String, val created: Long, val dismissed: Boolean = false)

/** ما تنتجه المراجعة قبل حفظه. */
data class NewInsight(val kind: InsightKind, val text: String, val ref: String)

object Consolidation {

    /** ملاحظتان متشابهتان جداً (تشابه الكلمات ٨٠٪ فأكثر، أو النص نفسه). */
    fun duplicates(notes: List<Pair<Long, String>>, threshold: Double = 0.8): List<Pair<Long, Long>> {
        val toks = notes.map { (id, t) -> Triple(id, Tokens.of(t).toSet(), Arabic.normalize(t).trim()) }
        val out = mutableListOf<Pair<Long, Long>>()
        for (i in toks.indices) for (j in i + 1 until toks.size) {
            val (a, ta, na) = toks[i]
            val (b, tb, nb) = toks[j]
            if (na.isNotEmpty() && na == nb) { out += a to b; continue }
            if (ta.size < 3 || tb.size < 3) continue
            val inter = (ta intersect tb).size.toDouble()
            val union = (ta union tb).size.toDouble()
            if (union > 0 && inter / union >= threshold) out += a to b
        }
        return out
    }

    /**
     * مرشحو التعارض: ذكريات حالية من النوع نفسه (حقيقة، قرار، تفضيل) وعن الموضوع نفسه بنصوص مختلفة.
     * الذكاء يحكم بعدها هل بينها تعارض حقيقي.
     */
    fun conflictGroups(memories: List<Memory>): List<List<Memory>> =
        memories.filter { it.current && it.kind in setOf(MemKind.FACT, MemKind.DECISION, MemKind.PREFERENCE) && it.subject.isNotBlank() }
            .groupBy { it.kind to Arabic.normalize(it.subject).trim() }
            .values
            .filter { g -> g.size >= 2 && g.map { Arabic.normalize(it.text).trim() }.toSet().size >= 2 }

    // تُوحَّد كما يُوحَّد النص (ئ ← ي، ة ← ه، بلا تشكيل) قبل المقارنة
    private val HEAD = Arabic.normalize("أسئلة معلّقة")
    private val HEAD_WORD = Arabic.normalize("أسئلة")

    /** الأسئلة المعلّقة من ملخصات المحادثات (البنود تحت عنوان «أسئلة معلّقة»). */
    fun openQuestions(summaries: List<Pair<Long, String>>): List<Pair<Long, String>> {
        val out = mutableListOf<Pair<Long, String>>()
        for ((conv, s) in summaries) {
            var inside = false
            for (raw in s.lines()) {
                val line = raw.trim()
                val n = Arabic.normalize(line)
                val isHeading = !line.startsWith("-") && line.isNotEmpty()
                if (n.contains(HEAD)) {
                    inside = true
                    // العنوان والبند في سطر واحد: «- أسئلة معلّقة: …»
                    line.substringAfter(":", "").trim().takeIf { it.length > 3 }?.let { out += conv to it }
                    continue
                }
                if (inside && isHeading && !n.contains(HEAD_WORD)) inside = false
                if (inside && line.startsWith("-")) line.removePrefix("-").trim().takeIf { it.length > 3 }?.let { out += conv to it }
            }
        }
        return out
    }

    /** المهام غير المنجزة التي فات موعدها. (المعرف، العنوان، الموعد) */
    fun overdue(tasks: List<Triple<Long, String, Pair<String, Long>>>, now: Long): List<Triple<Long, String, Pair<String, Long>>> =
        tasks.filter { (_, _, sd) -> sd.first != "done" && sd.second in 1 until now }

    /** يمنع تكرار التنبيه نفسه (المحفوظ سابقاً، ولو أُغلق). */
    fun fresh(existing: List<Insight>, candidates: List<NewInsight>): List<NewInsight> {
        val seen = existing.map { it.kind to it.ref }.toHashSet()
        return candidates.filter { seen.add(it.kind to it.ref) }
    }

    /** التنبيهات كعناصر في العقل (غير المغلقة فقط). */
    fun items(insights: List<Insight>): List<KItem> = insights.filter { !it.dismissed }.map {
        KItem("insight:${it.id}", KType.INSIGHT, it.kind.label, it.text, it.created, it.ref.split(',').filter { r -> r.contains(':') }.toSet())
    }
}
