package app.notes.brain

import app.notes.ai.Arabic
import kotlin.math.exp
import kotlin.math.ln
import kotlin.math.sqrt

/**
 * العقل الشامل للتطبيق: كل بيانات التطبيق (ملاحظات، محادثات، ملفات، ملخصات، إعدادات، وأي وحدة قادمة)
 * تُقدَّم للذكاء بشكل موحّد عبر «موصلات» تُسجَّل في [BrainRegistry]، ويبحث فيها [Retriever] بحثاً هجيناً،
 * ويبني منها [ContextBuilder] ما يُعطى للذكاء ضمن حد معلوم.
 * هذا الملف بلا اعتماد على أندرويد، فيُختبر آلياً.
 */

/** نوع العنصر في العقل. */
enum class KType(val label: String) {
    INSIGHT("تنبيه مراجعة"), MEMORY("ذاكرة"), PROJECT("مشروع"), TASK("مهمة"), NOTE("ملاحظة"), EPISODE("ملخص محادثة"), CHAT("محادثة"), FILE("ملف"), SUMMARY("ملخص كتاب"), PREF("إعدادات"), OTHER("عنصر"),
}

/**
 * عنصر معرفة موحّد من أي وحدة.
 * [key] معرّف فريد مثل "note:12"، و[links] مفاتيح عناصر أو مجموعات مرتبطة به (مثل "conv:3" أو "note:7").
 */
data class KItem(
    val key: String,
    val type: KType,
    val title: String,
    val text: String,
    val time: Long,
    val links: Set<String> = emptySet(),
)

/** موصل بيانات: أي وحدة في التطبيق (حالية أو مستقبلية) تقدّم عناصرها للعقل عبره. */
interface DataConnector {
    val name: String
    suspend fun load(): List<KItem>
}

/** سجل الموصلات: تُضاف الوحدات الجديدة هنا دون تغيير الذكاء نفسه. */
class BrainRegistry {
    private val connectors = mutableListOf<DataConnector>()
    fun register(c: DataConnector) { if (connectors.none { it.name == c.name }) connectors += c }
    val names: List<String> get() = connectors.map { it.name }

    /** كل العناصر من كل الموصلات؛ الموصل الذي يفشل لا يوقف الباقي. */
    suspend fun loadAll(): List<KItem> = connectors.flatMap { c -> runCatching { c.load() }.getOrDefault(emptyList()) }
}

/** تقطيع النص العربي إلى جذور تقريبية للمطابقة (يتجاهل «ال» والضمائر والجموع الشائعة). */
object Tokens {
    private val stop = setOf(
        "في", "من", "علي", "الي", "عن", "مع", "هذا", "هذه", "ذلك", "تلك", "التي", "الذي", "كان", "كانت", "هل", "ما", "ماذا",
        "كيف", "متي", "اين", "لماذا", "كم", "ثم", "او", "ان", "لا", "لم", "لن", "قد", "كل", "بعد", "قبل", "عند", "انا", "انت",
        "هو", "هي", "نحن", "لي", "لك", "له", "به", "بها", "فيه", "فيها", "منه", "منها", "ايضا", "جدا", "يا", "و",
        "the", "a", "an", "of", "to", "in", "and", "is", "what", "how",
    )
    private val prefixes = listOf("وال", "بال", "فال", "كال", "لل", "ال", "و")
    private val suffixes = listOf("ات", "ون", "ين", "ها", "هم", "كم", "نا", "ه", "ي", "ا")

    fun stem(w: String): String {
        var s = w
        for (p in prefixes) if (s.startsWith(p) && s.length - p.length >= 3) { s = s.removePrefix(p); break }
        for (x in suffixes) if (s.endsWith(x) && s.length - x.length >= 3) { s = s.removeSuffix(x); break }
        return s
    }

    fun of(text: String): List<String> = Arabic.words(text).filter { it !in stop }.map { stem(it) }.filter { it.length >= 2 }
}

/** فهم الإشارات الزمنية في السؤال: أمس، اليوم، الأسبوع الماضي، الشهر الماضي، قبل N أيام… */
object TimeFilter {
    private const val DAY = 86_400_000L

    /** يعيد [بداية، نهاية) أو null إن لم يذكر السؤال زمناً. */
    fun parse(query: String, now: Long): LongRange? {
        val q = Arabic.normalize(query)
        val startOfToday = now - Math.floorMod(now + 3 * 3_600_000L, DAY) // تقريب بتوقيت +٣
        Regex("قبل\\s+(\\d+)\\s+(يوم|ايام)").find(q)?.let {
            val n = it.groupValues[1].toLong()
            val s = startOfToday - n * DAY
            return s until s + DAY
        }
        return when {
            q.contains("قبل يومين") -> (startOfToday - 2 * DAY) until (startOfToday - DAY)
            q.contains("قبل اسبوع") -> (startOfToday - 9 * DAY) until (startOfToday - 5 * DAY)
            q.contains("امس") || q.contains("البارحه") -> (startOfToday - DAY) until startOfToday
            q.contains("اليوم") -> startOfToday until now + 1
            q.contains("الاسبوع الماضي") -> (startOfToday - 14 * DAY) until (startOfToday - 6 * DAY)
            q.contains("هذا الاسبوع") -> (startOfToday - 7 * DAY) until now + 1
            q.contains("الشهر الماضي") -> (startOfToday - 60 * DAY) until (startOfToday - 25 * DAY)
            q.contains("هذا الشهر") -> (startOfToday - 30 * DAY) until now + 1
            else -> null
        }
    }
}

data class Scored(val item: KItem, val score: Double, val why: String)

/**
 * البحث الهجين في كل بيانات التطبيق: كلمات (بأوزان تشبه BM25) + معنى (بصمات المعنى إن وُجدت)
 * + زمن (إن ذكر السؤال زمناً) + حداثة خفيفة + تتبّع الروابط (عناصر مرتبطة بأفضل النتائج).
 */
class Retriever(
    private val items: List<KItem>,
    private val vectorOf: (KItem) -> FloatArray? = { null },
) {
    private val docs = items.map { it to Tokens.of(it.title + " " + it.text) }
    private val titles = items.associate { it.key to Tokens.of(it.title).toSet() }
    private val df: Map<String, Int> = HashMap<String, Int>().also { m ->
        docs.forEach { (_, toks) -> toks.toSet().forEach { m[it] = (m[it] ?: 0) + 1 } }
    }
    private val byLink: Map<String, List<KItem>> = HashMap<String, MutableList<KItem>>().also { m ->
        items.forEach { item -> (item.links + item.key).forEach { k -> m.getOrPut(k) { mutableListOf() } += item } }
    }

    fun search(query: String, now: Long, limit: Int = 20, queryVector: FloatArray? = null): List<Scored> {
        val q = Tokens.of(query).toSet()
        val range = TimeFilter.parse(query, now)
        val n = docs.size.coerceAtLeast(1)
        val scored = docs.mapNotNull { (item, toks) ->
            var s = 0.0
            val why = mutableListOf<String>()
            if (q.isNotEmpty()) {
                val tf = toks.groupingBy { it }.eachCount()
                var kw = 0.0
                val title = titles[item.key].orEmpty()
                for (t in q) {
                    val f = tf[t] ?: continue
                    val idf = ln(1.0 + n.toDouble() / (df[t] ?: 1))
                    kw += idf * f / (f + 1.2)
                    // المطابقة في العنوان (اسم المشروع أو الملف أو المحادثة) أقوى من المطابقة في النص
                    if (t in title) kw += idf * 0.6
                }
                if (kw > 0) { s += kw; why += "كلمات" }
            }
            if (queryVector != null) {
                val v = vectorOf(item)
                if (v != null) {
                    val c = cosine(v, queryVector)
                    if (c > 0.35) { s += c * 4; why += "معنى" }
                }
            }
            if (range != null && item.time in range) { s += 3.0; why += "زمن" }
            if (s <= 0) return@mapNotNull null
            val ageDays = ((now - item.time).coerceAtLeast(0)) / 86_400_000.0
            s += 0.4 * exp(-ageDays / 30.0) // الأحدث أولى عند التساوي
            Scored(item, s, why.joinToString("+"))
        }.sortedByDescending { it.score }.toMutableList()

        // السؤال زمني بلا كلمات مطابقة: كل ما في تلك الفترة، الأحدث أولاً
        if (scored.isEmpty() && range != null) {
            items.filter { it.time in range }.sortedByDescending { it.time }.forEach { scored += Scored(it, 1.0, "زمن") }
        }

        // تتبّع الروابط: ما يتصل بأفضل النتائج (نفس المحادثة، أو ملاحظة مرتبطة)
        val top = scored.take(5).toList()
        val seen = scored.map { it.item.key }.toHashSet()
        for (r in top) {
            val neighbours = (r.item.links + r.item.key).flatMap { byLink[it].orEmpty() }
                .filter { it.key !in seen }
                .sortedBy { kotlin.math.abs(it.time - r.item.time) }
                .take(3)
            neighbours.forEach { nb -> seen += nb.key; scored += Scored(nb, r.score * 0.5, "مرتبط بـ ${r.item.key}") }
        }
        return scored.sortedByDescending { it.score }.take(limit)
    }

    private fun cosine(a: FloatArray, b: FloatArray): Double {
        var s = 0.0; var na = 0.0; var nb = 0.0
        for (i in a.indices) { s += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i] }
        return if (na == 0.0 || nb == 0.0) 0.0 else s / (sqrt(na) * sqrt(nb))
    }
}

/**
 * يبني ما يُعطى للذكاء من العقل ضمن حد معلوم:
 * إن كانت كل بيانات التطبيق تتسع للحد أُعطيت كلها (جزء ثابت يُخزَّن مؤقتاً)،
 * وإلا أُعطي الذكاء أعداد كل نوع + أكثر العناصر صلة بالسؤال + الأحدث.
 */
object ContextBuilder {
    data class Context(val stable: String, val volatile: String, val all: Boolean)

    fun build(items: List<KItem>, results: List<Scored>, budget: Int, fmt: (Long) -> String): Context {
        fun line(it: KItem) = "- [${it.type.label}${if (it.title.isNotBlank()) ": ${it.title}" else ""}] " +
            (if (it.time > 0) "(${fmt(it.time)}) " else "") +
            it.text.replace(Regex("\\s+"), " ").trim()
        val counts = KType.values().mapNotNull { t -> items.count { it.type == t }.takeIf { it > 0 }?.let { "${t.label}: $it" } }
            .joinToString("، ")
        val total = items.sumOf { line(it).length + 1 }

        if (total <= budget) {
            // كل شيء يتسع: مرتباً بالنوع ثم الزمن (الأقدم أولاً، فالجديد يُضاف في الآخر)
            val stable = buildString {
                append("كل بيانات التطبيق (${items.size} عنصراً — $counts):\n")
                KType.values().forEach { t ->
                    val group = items.filter { it.type == t }.sortedBy { it.time }
                    if (group.isNotEmpty()) {
                        append("\n== ${t.label} ==\n")
                        group.forEach { append(line(it)).append('\n') }
                    }
                }
            }
            val volatile = if (results.isEmpty()) "" else buildString {
                append("أقرب ما في التطبيق لكلامه الآن: ")
                append(results.take(8).joinToString("، ") { "${it.item.type.label} «${it.item.text.take(40).replace('\n', ' ')}»" })
            }
            return Context(stable, volatile, all = true)
        }

        // لا يتسع: الأعداد + الأكثر صلة + الأحدث، ضمن الحد
        val volatile = buildString {
            append("في التطبيق ${items.size} عنصراً ($counts). هذه أكثرها صلة بكلامه (من بحث في كل التطبيق):\n")
            val shown = HashSet<String>()
            for (r in results) {
                val l = line(r.item).take(3000) + "\n"
                if (length + l.length > budget * 0.8) break
                append(l); shown += r.item.key
            }
            append("\nأحدث ما أُضيف:\n")
            for (it in items.sortedByDescending { it.time }) {
                if (it.key in shown) continue
                val l = line(it).take(400) + "\n"
                if (length + l.length > budget) break
                append(l)
            }
        }
        return Context("", volatile, all = false)
    }
}
