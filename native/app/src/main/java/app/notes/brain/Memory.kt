package app.notes.brain

import app.notes.ai.Arabic
import org.json.JSONObject

/**
 * الذاكرة الموحدة طويلة المدى: حقائق وقرارات وتفضيلات وتعليمات وافتراضات واقتراحات،
 * لكل منها نوع وموضوع ومصدر. لا يُمحى شيء عند التغيير: القديم يُعلَّم «قديماً» ويُشار إلى ما استبدله.
 * بلا اعتماد على أندرويد، فيُختبر آلياً.
 */
enum class MemKind(val id: String, val label: String) {
    FACT("fact", "حقيقة"),
    DECISION("decision", "قرار"),
    PREFERENCE("preference", "تفضيل"),
    INSTRUCTION("instruction", "تعليمة"),
    ASSUMPTION("assumption", "افتراض"),
    SUGGESTION("suggestion", "اقتراح");

    companion object {
        fun of(s: String) = values().firstOrNull { it.id == s.trim().lowercase() } ?: FACT
    }
}

/** ذكرى محفوظة. [status] current أو outdated، و[replacedBy] معرّف الذكرى التي حلّت محلها. */
data class Memory(
    val id: Long, val kind: MemKind, val subject: String, val text: String,
    val status: String, val source: String, val created: Long, val replacedBy: Long = 0,
) {
    val current get() = status == "current"
}

/** ما اقترح الذكاء حفظه: [replaces] معرّف ذكرى قديمة يحلّ محلها (0 إن كانت جديدة). */
data class MemCandidate(val kind: MemKind, val subject: String, val text: String, val replaces: Long)

/** خطة تطبيق المقترحات: ما يُضاف، وما يُعلَّم قديماً (بمعرّف الجديد الذي يحلّ محله بعد إضافته). */
data class MemPlan(val add: List<MemCandidate>, val outdate: List<Pair<Long, Int>>)

object MemoryLogic {
    /** تعليمات استخراج الذاكرة من حوار. */
    const val SYSTEM =
        "أنت تدير الذاكرة طويلة المدى لمساعد شخصي. اقرأ آخر حوار، واستخرج فقط ما يستحق أن يُتذكر طويلاً: " +
            "حقائق ثابتة عن المستخدم أو عمله (fact)، وقرارات اتخذها (decision)، وتفضيلاته (preference)، " +
            "وتعليمات صريحة طلب أن تتبعها دائماً (instruction)، وافتراضات غير مؤكدة (assumption)، واقتراحات لم يقرّها بعد (suggestion). " +
            "تجاهل الكلام العابر والتحيات والأسئلة المؤقتة. إن غيّرت معلومة ذكرى موجودة فاذكر رقمها في replaces. " +
            "لا تكرر ما هو محفوظ أصلاً. اكتب كل ذكرى جملة قصيرة واضحة بالعربية.\n" +
            "أعد JSON فقط: {\"memories\":[{\"kind\":\"fact|decision|preference|instruction|assumption|suggestion\",\"subject\":\"موضوع قصير\",\"text\":\"الذكرى\",\"replaces\":0}]}" +
            " أو {\"memories\":[]} إن لم يوجد ما يستحق."

    /** نص الطلب: الحوار الأخير والذكريات الحالية المتصلة به (بأرقامها). */
    fun user(dialog: String, known: List<Memory>): String = buildString {
        if (known.isNotEmpty()) {
            append("الذكريات الحالية:\n")
            known.forEach { append("${it.id}. [${it.kind.id}] ${it.subject}: ${it.text}\n") }
            append('\n')
        }
        append("آخر حوار:\n").append(dialog.take(6000))
    }

    fun parse(raw: String): List<MemCandidate> {
        val s = raw.indexOf('{'); val e = raw.lastIndexOf('}')
        if (s < 0 || e <= s) return emptyList()
        return runCatching {
            val arr = JSONObject(raw.substring(s, e + 1)).optJSONArray("memories") ?: return emptyList()
            (0 until arr.length()).mapNotNull { i ->
                val o = arr.optJSONObject(i) ?: return@mapNotNull null
                val text = o.optString("text").trim()
                if (text.length < 3) return@mapNotNull null
                MemCandidate(MemKind.of(o.optString("kind")), o.optString("subject").trim().take(60), text.take(400), o.optLong("replaces", 0))
            }
        }.getOrDefault(emptyList())
    }

    /**
     * يقرر ما يُحفظ: يتجاهل المكرر (نفس النص لذكرى حالية)، ولا يقبل استبدال ذكرى غير موجودة أو قديمة أصلاً.
     * الاستبدال لا يمحو القديم، بل يعلّمه قديماً.
     */
    fun plan(existing: List<Memory>, candidates: List<MemCandidate>): MemPlan {
        fun norm(s: String) = Arabic.normalize(s).replace(Regex("[^\\p{L}\\p{N}]+"), " ").trim()
        val currentTexts = existing.filter { it.current }.map { norm(it.text) }.toHashSet()
        val add = mutableListOf<MemCandidate>()
        val outdate = mutableListOf<Pair<Long, Int>>()
        for (c in candidates) {
            val n = norm(c.text)
            if (n in currentTexts) continue
            currentTexts += n
            val old = existing.firstOrNull { it.id == c.replaces && it.current }
            if (old != null) outdate += old.id to add.size
            add += c.copy(replaces = old?.id ?: 0)
        }
        return MemPlan(add, outdate)
    }

    /** الذكريات كعناصر في العقل: القديم يبقى، موسوماً بأنه قديم وبما حلّ محله. */
    fun items(memories: List<Memory>): List<KItem> {
        val byId = memories.associateBy { it.id }
        return memories.map { m ->
            val text = buildString {
                append("${m.kind.label}: ${m.text}")
                if (!m.current) {
                    append(" (قديم")
                    byId[m.replacedBy]?.let { append("، حلّ محله: ${it.text}") }
                    append(")")
                }
            }
            KItem("mem:${m.id}", KType.MEMORY, m.subject, text, m.created, setOfNotNull(m.source.takeIf { it.contains(':') }))
        }
    }

    /** التعليمات والتفضيلات الحالية: تصل الذكاء مع كل رسالة وهي ملزمة له. */
    fun standing(memories: List<Memory>): String {
        val list = memories.filter { it.current && (it.kind == MemKind.INSTRUCTION || it.kind == MemKind.PREFERENCE) }
        if (list.isEmpty()) return ""
        return "تعليماته وتفضيلاته الدائمة (التزم بها):\n" + list.joinToString("\n") { "- ${it.text}" }
    }
}
